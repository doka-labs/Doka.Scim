using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Bulk requests through the transport-free entry, driven with a hand-built operation context and a real store,
///     the way a file channel calls them.
/// </summary>
public abstract class ScimBulkOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string UserThenGroup = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"u",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"carol"}},
        {"method":"POST","path":"/Groups","bulkId":"g",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"team",
        "members":[{"value":"bulkId:u"}]}}]}
        """;

    protected ScimBulkOperationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_UserAndAGroupReferringToIt_CreatesBothAndLinksTheMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var outcome = await ExecuteAsync(host, null, cancellationToken);

        // Assert
        Assert.Equal(ScimBulkOperationAnswer.Result, outcome.Answer);
        var operations = Assert.IsType<JsonArray>(outcome.Result?["Operations"]);
        Assert.Equal(
            ["201", "201"],
            operations
                .Select(row => row?["status"]
                    ?.GetValue<string>())
                .ToArray());

        var userId = operations[0]?["response"]?["id"]
            ?.GetValue<string>();

        Assert.NotNull(userId);
        Assert.Equal(
            userId,
            operations[1]?["response"]?["members"]?[0]?["value"]
                ?.GetValue<string>());

        Assert.Equal((1, 1), await CountAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_MoreOperationsThanTheGrantAllows_RejectsWith413AndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var capabilities = new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Channel bearer")],
            bulkMaxOperations: 1);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(host, capabilities, cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.ContentTooLarge, rejected.Status);
        Assert.Equal((0, 0), await CountAsync(host, cancellationToken));
    }

    private static async Task<(int Users, int Groups)> CountAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var read = host.Provider.CreateAsyncScope();
        var db = read.ServiceProvider.GetRequiredService<ScimAdapterContext>();

        return (await db
            .Set<ScimUser>()
            .CountAsync(cancellationToken), await db
            .Set<ScimGroup>()
            .CountAsync(cancellationToken));
    }

    private static async Task<ScimBulkOperationOutcome> ExecuteAsync(
        ScimAdapterHost host,
        ScimServiceCapabilities? capabilities,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));
        var types = new[] { ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group };
        var services = new ChannelServices(operation.ServiceProvider, new Access(types, capabilities));
        var context = new ScimOperationContext(caller, services, ScimHttpMethods.Post)
        {
            Catalog = new ScimResourceCatalog(types),
        };

        var request = new ScimBulkOperationRequest
        {
            IsPost = true,
            Admission = () => new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System),
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            ReadSelection = _ => (null, null),
            ReadBodyAsync = (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(UserThenGroup)),
            ResponseStarted = () => false,
            TransportQualifiedAsync = () => Task.FromResult(false),
        };

        return await ScimBulkOperation.ExecuteAsync(context, request, cancellationToken);
    }

    /// <summary>The services of one channel request: the host's scope with the channel's access decisions.</summary>
    private sealed class ChannelServices : IServiceProvider
    {
        private readonly Access _access;
        private readonly IServiceProvider _scope;

        internal ChannelServices(
            IServiceProvider scope,
            Access access
        )
        {
            _scope = scope;
            _access = access;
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
                : _scope.GetService(serviceType);
    }

    private sealed class Access : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
    {
        private readonly ScimServiceCapabilities? _capabilities;
        private readonly ScimResourceTypeDefinition[] _types;

        internal Access(
            ScimResourceTypeDefinition[] types,
            ScimServiceCapabilities? capabilities
        )
        {
            _types = types;
            _capabilities = capabilities;
        }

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
                resourceTypes: _types,
                capabilities: _capabilities));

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
