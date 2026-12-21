using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDiscoveryOperationSpecification<TServer>
{
    private const int GrantedPageSize = 7;

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ServiceProviderConfigWithANarrowerSearchGrant_PublishesTheNarrowedSearch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var grant = new ScimSearchGrant(
            null,
            "narrow",
            new ScimSearchOptions
            {
                AllowFilter = false,
                AllowSort = false,
                MaximumPageSize = GrantedPageSize,
                DefaultPageSize = GrantedPageSize,
            });

        // Act
        var outcome = await ExecuteAsync(
            host,
            ScimDiscoveryEndpoint.ServiceProviderConfig,
            null,
            new SearchAccess(Types, grant),
            scope => scope,
            cancellationToken);

        // Assert
        Assert.Equal(ScimDiscoveryAnswer.Document, outcome.Answer);
        var filter = Assert.IsType<JsonObject>(outcome.Document?["filter"]);
        Assert.Equal(
            (false, GrantedPageSize, false),
            (filter["supported"]
                ?.GetValue<bool>(), filter["maxResults"]
                ?.GetValue<int>(), outcome
                .Document?["sort"]?["supported"]
                ?.GetValue<bool>()));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ServiceProviderConfigWithoutASearchExecutor_PublishesNoSearch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var grant = new ScimSearchGrant(null, "full");

        // Act
        var outcome = await ExecuteAsync(
            host,
            ScimDiscoveryEndpoint.ServiceProviderConfig,
            null,
            new SearchAccess(Types, grant),
            scope => new WithoutSearchExecutor(scope),
            cancellationToken);

        // Assert
        Assert.Equal(ScimDiscoveryAnswer.Document, outcome.Answer);
        Assert.Equal(
            (false, false),
            (outcome
                .Document?["filter"]?["supported"]
                ?.GetValue<bool>(), outcome
                .Document?["sort"]?["supported"]
                ?.GetValue<bool>()));
    }

    /// <summary>The host's scope as a host that registered no search executor.</summary>
    private sealed class WithoutSearchExecutor : IServiceProvider, IServiceProviderIsService
    {
        private readonly IServiceProvider _scope;

        internal WithoutSearchExecutor(
            IServiceProvider scope
        )
        {
            _scope = scope;
        }

        public object? GetService(
            Type serviceType
        ) => serviceType == typeof(IServiceProviderIsService)
            ? this
            : _scope.GetService(serviceType);

        public bool IsService(
            Type serviceType
        ) => serviceType != typeof(IScimIdentitySearch)
            && _scope
                .GetRequiredService<IServiceProviderIsService>()
                .IsService(serviceType);
    }

    /// <summary>Grants discovery like <see cref="Access" /> and searches of every type under one grant.</summary>
    private sealed class SearchAccess : IScimDiscoveryAccessResolver, IScimProvisioningAccessResolver
    {
        private readonly Access _discovery;
        private readonly ScimSearchGrant _grant;

        internal SearchAccess(
            ScimResourceTypeDefinition[] types,
            ScimSearchGrant grant
        )
        {
            _discovery = new Access(types);
            _grant = grant;
        }

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => _discovery.ResolveAsync(caller, endpoint, cancellationToken);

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
                (_, _) => true,
                _grant));
    }
}
