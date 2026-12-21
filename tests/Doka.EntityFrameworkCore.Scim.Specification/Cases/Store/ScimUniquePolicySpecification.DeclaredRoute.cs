namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateAsync_WorkerReferenceAtTheEquivalentUsersRoute_IsAccepted(
        int databaseLevel,
        int efLevel,
        bool explicitSource
    )
    {
        // Arrange
        await using var route = await DeclaredRoute.StartAsync(Server, databaseLevel, efLevel, explicitSource);

        // Act
        var created = await route.CreateAsync("worker", TestCancellationToken);

        // Assert
        Assert.Equal(1, created.Revision);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateAsync_UserReferenceToARouteDeclaredForWorkers_IsRejectedAsInvalidValue(
        int databaseLevel,
        int efLevel,
        bool explicitSource
    )
    {
        // Arrange
        await using var route = await DeclaredRoute.StartAsync(Server, databaseLevel, efLevel, explicitSource);
        await route.CreateAsync("worker", TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => route.CreateAsync("user", TestCancellationToken));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ActivateAttributeUniquenessAsync_WorkerReferenceAtTheEquivalentRoute_ClaimsItAndKeepsTheResources(
        int databaseLevel,
        int efLevel,
        bool explicitSource
    )
    {
        // Arrange
        await using var route = await DeclaredRoute.StartAsync(Server, databaseLevel, efLevel, explicitSource);
        await route.CreateAsync("worker", TestCancellationToken);
        _ = await Record.ExceptionAsync(() => route.CreateAsync("user", TestCancellationToken));

        // Act
        var claimed = await route.ActivateAsync(TestCancellationToken);

        // Assert
        Assert.Equal(1, claimed);
        Assert.Single(
            await route
                .Rig
                .Db
                .Set<ScimResourceRecord>()
                .ToListAsync(TestCancellationToken));
    }

    /// <summary>
    /// Workers mounted at the escaped Users route and assets that reference a worker or a user, written by a scope
    /// whose reference catalog names the workers explicitly or only through the resource catalog.
    /// </summary>
    private sealed class DeclaredRoute : IAsyncDisposable
    {
        private readonly ScimProvisioningScope _scope;

        private readonly ScimResourceTypeDefinition _worker = new(
            "Worker",
            "/%55sers",
            new ScimSchemaDefinition("urn:example:Worker", "Worker", []));

        private DeclaredRoute(
            UniqueStore rig,
            bool explicitSource
        )
        {
            Rig = rig;
            _scope = new ScimProvisioningScope(
                "tenant",
                "feed",
                "admin",
                serviceBase: new Uri("https://example.test/"),
                referenceTypes: explicitSource
                    ? [_worker]
                    : null).WithReferenceCatalog(
                new ScimResourceCatalog([ScimUniquePolicyValues.DeclaredRoute.Original, _worker]));
        }

        internal UniqueStore Rig { get; }

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<DeclaredRoute> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool explicitSource
        ) => new(await UniqueStore.StartAsync(server, databaseLevel, efLevel), explicitSource);

        /// <summary>Creates an asset whose worker or user attribute references Users/one.</summary>
        internal Task<ScimResourceSnapshot> CreateAsync(
            string attribute,
            CancellationToken cancellationToken
        ) => Rig.Store.CreateAsync(
            _scope,
            ScimUniquePolicyValues.DeclaredRoute.Original,
            ScimResourceInputValidator.Parse(
                Encoding.UTF8.GetBytes($$"""{"schemas":["urn:example:Asset"],"{{attribute}}":"Users/one"}"""),
                ScimUniquePolicyValues.DeclaredRoute.Original),
            cancellationToken);

        internal Task<int> ActivateAsync(
            CancellationToken cancellationToken
        ) => Rig.Store.ActivateAttributeUniquenessAsync(
            _scope,
            new ScimResourceCatalog([ScimUniquePolicyValues.DeclaredRoute.WorkerAsset(ScimUniqueness.Server), _worker]),
            ScimUniquePolicyValues.DeclaredRoute.Original.BaseSchema,
            "worker",
            (_, _, _, _) => true,
            cancellationToken);
    }
}
