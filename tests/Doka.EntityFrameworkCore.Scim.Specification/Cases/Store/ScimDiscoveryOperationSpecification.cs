using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Conditions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Discovery reads through the transport-free entry, driven with a hand-built operation context, the way a file
///     channel calls them.
/// </summary>
public abstract partial class ScimDiscoveryOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimDiscoveryOperationSpecification(
        TServer server
    ) : base(server) { }

    private static ScimResourceTypeDefinition[] Types
        => [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group];

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_Schemas_ReturnsTheListOfTheReadableSchemas(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var outcome = await ExecuteAsync(host, ScimDiscoveryEndpoint.Schemas, null, cancellationToken);

        // Assert
        Assert.Equal(ScimDiscoveryAnswer.Document, outcome.Answer);
        var resources = Assert.IsType<JsonArray>(outcome.Document?["Resources"]);
        Assert.Contains(
            ScimIdentitySchemas.User.Id,
            resources
                .Select(resource => resource?["id"]
                    ?.GetValue<string>())
                .ToArray());

        Assert.Equal(
            resources.Count,
            outcome
                .Document?["totalResults"]
                ?.GetValue<int>());
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ResourceTypeEntry_ReturnsTheEntryAtItsLocation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var outcome = await ExecuteAsync(host, ScimDiscoveryEndpoint.ResourceTypes, "User", cancellationToken);

        // Assert
        Assert.Equal(ScimDiscoveryAnswer.Document, outcome.Answer);
        Assert.Equal(
            "User",
            outcome
                .Document?["id"]
                ?.GetValue<string>());

        Assert.Equal("https://scim.example/scim/ResourceTypes/User", outcome.ContentLocation);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ServiceProviderConfig_ReturnsTheConfigurationWithoutAChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var outcome = await ExecuteAsync(host, ScimDiscoveryEndpoint.ServiceProviderConfig, null, cancellationToken);

        // Assert
        Assert.Equal(ScimDiscoveryAnswer.Document, outcome.Answer);
        Assert.Equal("https://scim.example/scim/ServiceProviderConfig", outcome.ContentLocation);
        Assert.NotNull(outcome.Document?["authenticationSchemes"]);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_UnknownResourceTypeEntry_RejectsWith404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            host,
            ScimDiscoveryEndpoint.ResourceTypes,
            "Unknown",
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.NotFound, rejected.Status);
    }

    private static Task<ScimDiscoveryOutcome> ExecuteAsync(
        ScimAdapterHost host,
        ScimDiscoveryEndpoint endpoint,
        string? id,
        CancellationToken cancellationToken
    ) => ExecuteAsync(host, endpoint, id, new Access(Types), scope => scope, cancellationToken);

    private static async Task<ScimDiscoveryOutcome> ExecuteAsync(
        ScimAdapterHost host,
        ScimDiscoveryEndpoint endpoint,
        string? id,
        IScimDiscoveryAccessResolver access,
        Func<IServiceProvider, IServiceProvider> scopeOf,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));
        var services = new ChannelServices(scopeOf(operation.ServiceProvider), access);
        var context = new ScimOperationContext(caller, services, ScimHttpMethods.Get)
        {
            Catalog = new ScimResourceCatalog(Types),
        };

        var request = new ScimDiscoveryRequest
        {
            Endpoint = endpoint,
            Id = id,
            Method = ScimHttpMethods.Get,
            Admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System),
            Conditions = ScimConditionFields.None,
            HasFilter = () => false,
            ResolveId = raw => raw,
        };

        return await ScimDiscoveryOperation.ExecuteAsync(context, request, cancellationToken);
    }

    /// <summary>The services of one channel request: the host's scope with the channel's access decisions.</summary>
    private sealed class ChannelServices : IServiceProvider
    {
        private readonly IScimDiscoveryAccessResolver _access;
        private readonly IServiceProvider _scope;

        internal ChannelServices(
            IServiceProvider scope,
            IScimDiscoveryAccessResolver access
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
            : (serviceType == typeof(IScimDiscoveryAccessResolver)
                || serviceType == typeof(IScimProvisioningAccessResolver))
            && serviceType.IsInstanceOfType(_access)
                ? _access
                : _scope.GetService(serviceType);
    }

    private sealed class Access : IScimDiscoveryAccessResolver
    {
        private readonly ScimResourceTypeDefinition[] _types;

        internal Access(
            ScimResourceTypeDefinition[] types
        )
        {
            _types = types;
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
                capabilities: new ScimServiceCapabilities(
                    [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Channel bearer")])));
    }
}
