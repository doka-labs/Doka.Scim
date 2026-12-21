using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Searches through the transport-free entry, driven with a hand-built operation context and a real store, the
///     way a file channel calls them.
/// </summary>
public abstract class ScimSearchOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string TwoUsers = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"a",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"Alice"}},
        {"method":"POST","path":"/Users","bulkId":"c",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"carol","displayName":"Carol"}}]}
        """;

    protected ScimSearchOperationSpecification(
        TServer server
    ) : base(server) { }

    private static ScimResourceTypeDefinition[] Types
        => [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group];

    private static Func<ScimOperationContext, ScimBodyLimits> Limits => _ => new ScimBodyLimits(
        64,
        ScimPatchParser.DefaultMaximumOperations,
        new ScimFilterLimits());

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_FilteredCollectionSearch_ReturnsTheMatchingUserWithTheSelectedAttributes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await SeedAsync(host, cancellationToken);

        // Act
        var outcome = await SearchAsync(host, null, "userName eq \"carol\"", cancellationToken);

        // Assert
        Assert.Equal(ScimSearchOperationAnswer.Page, outcome.Answer);
        var page = Assert.IsType<JsonObject>(JsonNode.Parse(outcome.Body));
        Assert.Equal(
            1,
            page["totalResults"]
                ?.GetValue<int>());

        var resources = Assert.IsType<JsonArray>(page["Resources"]);
        var user = Assert.IsType<JsonObject>(Assert.Single(resources));
        Assert.Equal(
            "carol",
            user["userName"]
                ?.GetValue<string>());

        Assert.Equal(
            ["id", "schemas", "userName"],
            user
                .Select(member => member.Key)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_FilterThatDoesNotParse_RejectsWithInvalidFilter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => SearchAsync(host, null, "userName eq", cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, rejected.Status);
        Assert.Equal(ScimErrorKeywords.InvalidFilter, rejected.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_SecondSearchBeyondTheClientBudget_RejectsWith429(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var rate = new ScimSearchRateOptions
        {
            Acquisition = ScimSearchRateAcquisition.ClientOnly,
            Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1)),
        };

        await SearchAsync(host, rate, "userName eq \"carol\"", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => SearchAsync(
            host,
            rate,
            "userName eq \"carol\"",
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.TooManyRequests, rejected.Status);
    }

    private static async Task SeedAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();
        var context = new ScimOperationContext(
            Caller(),
            new ChannelServices(operation.ServiceProvider, null),
            ScimHttpMethods.Post)
        {
            Catalog = new ScimResourceCatalog(Types),
        };

        var request = new ScimBulkOperationRequest
        {
            IsPost = true,
            Admission = Admission,
            BodyLimits = Limits,
            ReadSelection = _ => (null, null),
            ReadBodyAsync = (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(TwoUsers)),
            ResponseStarted = () => false,
            TransportQualifiedAsync = () => Task.FromResult(false),
        };

        var outcome = await ScimBulkOperation.ExecuteAsync(context, request, cancellationToken);
        Assert.Equal(ScimBulkOperationAnswer.Result, outcome.Answer);
    }

    private static async Task<ScimSearchOperationOutcome> SearchAsync(
        ScimAdapterHost host,
        ScimSearchRateOptions? rate,
        string filter,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();
        var context = new ScimOperationContext(
            Caller(),
            new ChannelServices(operation.ServiceProvider, rate),
            ScimHttpMethods.Get)
        {
            Catalog = new ScimResourceCatalog(Types),
        };

        KeyValuePair<string, string>[] query =
        [
            KeyValuePair.Create(ScimMessageMembers.Filter, filter),
            KeyValuePair.Create(ScimMessageMembers.Attributes, "userName"),
        ];

        var request = new ScimSearchOperationRequest
        {
            Path = ScimIdentityResourceTypes.User.Endpoint,
            Types = [ScimIdentityResourceTypes.User],
            MaximumBodyBytes = 64 * 1024,
            IsPost = false,
            MediaType = "application/scim+json",
            MaximumRequestTargetBytes = 8 * 1024,
            UriFilters = null,
            Conditions = new ScimConditionFields(null, null, null, null),
            ReadCursorBudget = (_, maximumCursorBytes) => maximumCursorBytes,
            ReadBodyAsync = (_, _) => throw new InvalidOperationException("A GET search has no body."),
            ReadQuery = () => query,
            ReadProjection = (_, values) => ScimSearchRequest.SplitProjection(values),
            BodyLimits = Limits,
            Admission = Admission,
            ResponseStarted = () => false,
        };

        return await ScimSearchOperation.ExecuteAsync(context, request, cancellationToken);
    }

    private static ClaimsPrincipal Caller() => new(
        new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));

    private static ScimLocalAdmission Admission() => new(new ScimAdmissionOptions(), TimeProvider.System);

    /// <summary>The services of one channel request: the host's scope with the channel's decisions.</summary>
    private sealed class ChannelServices : IServiceProvider
    {
        private readonly Access _access = new();
        private readonly ScimSearchRateOptions? _rate;
        private readonly IServiceProvider _scope;

        internal ChannelServices(
            IServiceProvider scope,
            ScimSearchRateOptions? rate
        )
        {
            _scope = scope;
            _rate = rate;
        }

        public object? GetService(
            Type serviceType
        ) => ScimTestChannels.IsChannelService(serviceType)
            ? ScimTestChannels
                .ServicesFor(ScimResourceCatalog.Standard, ScimResourceOperationValues.Scope.TenantId)
                .GetService(serviceType)
            : serviceType == typeof(IScimProvisioningAccessResolver)
            || serviceType == typeof(IScimDiscoveryAccessResolver)
                ? _access
                : serviceType == typeof(ScimSearchRateOptions)
                    ? _rate
                    : _scope.GetService(serviceType);
    }

    private sealed class Access : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
    {
        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                ScimResourceOperationValues.Scope.TenantId,
                ScimResourceOperationValues.Scope.SourceId,
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                resourceTypes: Types));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                ScimResourceOperationValues.Scope,
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                (_, _) => true));
    }
}
