using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Single-resource operations through the transport-free entry, driven with a hand-built operation context and
///     a real store, the way a file or REST channel calls them.
/// </summary>
public abstract class ScimResourceOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Alice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}
        """;

    private const string Bob = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob"}
        """;

    protected ScimResourceOperationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_GetOfAStoredUser_ReturnsTheRepresentationAtItsLocation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);

        // Act
        var outcome = await ExecuteAsync(host, ScimHttpMethods.Get, id, Alice, null, cancellationToken);

        // Assert
        Assert.Equal(ScimResourceOperationAnswer.Read, outcome.Answer);
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Null(outcome.Location);
        Assert.Equal("https://scim.example/scim/Users/" + id, outcome.ContentLocation);
        Assert.NotNull(outcome.Representation);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_GetOfAnUnknownUser_RejectsWith404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await CreateAliceAsync(host, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            host,
            ScimHttpMethods.Get,
            "unknown",
            Alice,
            null,
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.NotFound, rejected.Status);
        Assert.Equal("Resource not found.", rejected.Message);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PostOfANewUser_CommitsAndReturnsTheCreatedRepresentation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var outcome = await ExecuteAsync(host, ScimHttpMethods.Post, null, Bob, null, cancellationToken);

        // Assert
        Assert.Equal(ScimResourceOperationAnswer.Write, outcome.Answer);
        Assert.Equal(ScimHttpStatusCodes.Created, outcome.Status);
        var written = Assert.IsType<ScimResourceOperation.WriteResult>(outcome.Write);
        Assert.Equal("https://scim.example/scim/Users/" + written.Id, outcome.Location);
        Assert.NotNull(outcome.Representation);
        Assert.Equal("bob", await ReadUserNameAsync(host, written.Id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithAStaleIfMatch_RejectsWith412AndKeepsTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        var stale = new ScimConditionFields(["\"stale\""], null, null, null);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            host,
            ScimHttpMethods.Put,
            id,
            Bob,
            stale,
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.PreconditionFailed, rejected.Status);
        Assert.Equal("alice", await ReadUserNameAsync(host, id, cancellationToken));
    }

    private static async Task<string> CreateAliceAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var setup = host.Provider.CreateAsyncScope();
        var created = await setup
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                ScimResourceOperationValues.Scope,
                ScimIdentityResourceTypes.User,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(Alice), ScimIdentityResourceTypes.User),
                cancellationToken);

        return created
                .Resource
                .GetProperty(ScimAttributeNames.Id)
                .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");
    }

    private static async Task<string?> ReadUserNameAsync(
        ScimAdapterHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var read = host.Provider.CreateAsyncScope();
        var stored = await read
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(ScimResourceOperationValues.Scope, ScimIdentityResourceTypes.User, id, cancellationToken);

        return stored
            ?.Resource
            .GetProperty("userName")
            .GetString();
    }

    private static async Task<ScimResourceOperationOutcome> ExecuteAsync(
        ScimAdapterHost host,
        string method,
        string? id,
        string body,
        ScimConditionFields? conditions,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));
        var context = new ScimOperationContext(caller, new ChannelServices(operation.ServiceProvider), method)
        {
            Catalog = new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
        };

        var request = new ScimResourceOperationRequest
        {
            Type = ScimIdentityResourceTypes.User,
            Id = id,
            MediaType = "application/scim+json",
            Conditions = conditions ?? ScimConditionFields.None,
            Admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System),
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            ReadSelection = () => (null, null),
            ReadBodyAsync = _ => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(body)),
            ResponseStarted = () => false,
        };

        return await ScimResourceOperation.ExecuteAsync(context, request, cancellationToken);
    }

    /// <summary>The services of one channel operation: the host's scope with the channel's access decision.</summary>
    private sealed class ChannelServices : IServiceProvider
    {
        private readonly IServiceProvider _scope;

        internal ChannelServices(
            IServiceProvider scope
        )
        {
            _scope = scope;
        }

        public object? GetService(
            Type serviceType
        ) => ScimTestChannels.IsChannelService(serviceType)
            ? ScimTestChannels
                .ServicesFor(ScimResourceCatalog.Standard, ScimResourceOperationValues.Scope.TenantId)
                .GetService(serviceType)
            : serviceType == typeof(IScimProvisioningAccessResolver)
                ? new Access()
                : _scope.GetService(serviceType);
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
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
