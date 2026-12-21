namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdapterSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_ExistingServerValues_ClaimsTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.CreateOwnedAsync(cancellationToken);

        // Act
        var claimed = await lab.ActivateServerAsync(cancellationToken);

        // Assert
        Assert.Equal(1, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_SecondServerActivation_ClaimsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeClaimedAsync(cancellationToken);

        // Act
        var claimed = await lab.ActivateServerAsync(cancellationToken);

        // Assert
        Assert.Equal(0, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ClaimedCodes_KeepTheStoredSpelling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeClaimedAsync(cancellationToken);
        await using var scope = lab.Host.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var stored = await service.GetAsync(
            ScimAdapterValues.ClaimLab.Owner,
            ScimAdapterValues.ClaimLab.ServerType,
            lab.OwnedId,
            cancellationToken);

        // Assert
        Assert.NotNull(stored);
        Assert.Equal(
            $"a\0e{(char)0x0301}\U0001F30D",
            stored
                .Resource
                .GetProperty("codes")[0]
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CodesClaimedInTheSameSource_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeClaimedAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.CreateAsync(
            ScimAdapterValues.ClaimLab.Owner,
            ScimAdapterValues.ClaimLab.ServerType,
            cancellationToken));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, conflict.Status);
        Assert.Equal("uniqueness", conflict.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CodesClaimedInAnotherSource_CreatesAnotherResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeClaimedAsync(cancellationToken);

        // Act
        var next = await lab.CreateAsync(
            ScimAdapterValues.ClaimLab.Independent,
            ScimAdapterValues.ClaimLab.ServerType,
            cancellationToken);

        // Assert
        Assert.NotEqual(lab.OwnedId, IdOf(next.Resource));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CodesAfterTheOwnerDeletedTheClaim_ReclaimsBothCodes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeClaimedAsync(cancellationToken);
        await lab.CreateIndependentAsync(cancellationToken);
        await lab.DeleteAsync(
            ScimAdapterValues.ClaimLab.Owner,
            ScimAdapterValues.ClaimLab.ServerType,
            lab.OwnedId,
            cancellationToken);

        // Act
        var reclaimed = await lab.CreateAsync(
            ScimAdapterValues.ClaimLab.Owner,
            ScimAdapterValues.ClaimLab.ServerType,
            cancellationToken);

        // Assert
        Assert.Equal(
            2,
            reclaimed
                .Resource
                .GetProperty("codes")
                .GetArrayLength());
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_GlobalWithTheCodesInTwoSources_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReclaimedAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.ActivateGlobalAsync(cancellationToken));

        // Assert
        var collision = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, collision.Status);
        Assert.Equal("uniqueness", collision.ScimType);
    }

    [Theory]
    [DatabaseLines("owner")]
    [DatabaseLines("independent")]
    public async Task CreateAsync_CodesAfterTheRejectedGlobalActivation_Returns409Uniqueness(
        int databaseLevel,
        int efLevel,
        string sourceId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeRejectedGlobalAsync(cancellationToken);
        var inventory = new ScimProvisioningScope("tenant", sourceId, "client");

        // Act
        var error = await Record.ExceptionAsync(() => lab.CreateAsync(
            inventory,
            ScimAdapterValues.ClaimLab.ServerType,
            cancellationToken));

        // Assert
        var duplicate = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, duplicate.Status);
        Assert.Equal("uniqueness", duplicate.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_GlobalAfterTheDuplicateWasDeleted_ClaimsTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeRejectedGlobalAsync(cancellationToken);
        await lab.DeleteAsync(
            ScimAdapterValues.ClaimLab.Independent,
            ScimAdapterValues.ClaimLab.ServerType,
            lab.IndependentId,
            cancellationToken);

        // Act
        var claimed = await lab.ActivateGlobalAsync(cancellationToken);

        // Assert
        Assert.Equal(1, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_SecondGlobalActivation_ClaimsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeGlobalAsync(cancellationToken);

        // Act
        var claimed = await lab.ActivateGlobalAsync(cancellationToken);

        // Assert
        Assert.Equal(0, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ServerDefinitionAfterTheGlobalActivation_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeGlobalAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.CreateAsync(
            ScimAdapterValues.ClaimLab.Independent,
            ScimAdapterValues.ClaimLab.ServerType,
            cancellationToken));

        // Assert
        var stale = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, stale.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GlobalDefinitionWhileAnotherSourceHoldsTheCodes_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeGlobalAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.CreateAsync(
            ScimAdapterValues.ClaimLab.Independent,
            ScimAdapterValues.ClaimLab.GlobalType,
            cancellationToken));

        // Assert
        var held = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, held.Status);
        Assert.Equal("uniqueness", held.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GlobalDefinitionAfterTheHolderDeleted_TransfersBothCodes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ClaimLab.StartAsync(database, cancellationToken);
        await lab.ArrangeGlobalAsync(cancellationToken);
        await lab.DeleteAsync(
            ScimAdapterValues.ClaimLab.Owner,
            ScimAdapterValues.ClaimLab.GlobalType,
            lab.ReclaimedId,
            cancellationToken);

        // Act
        var transferred = await lab.CreateAsync(
            ScimAdapterValues.ClaimLab.Independent,
            ScimAdapterValues.ClaimLab.GlobalType,
            cancellationToken);

        // Assert
        Assert.Equal(
            2,
            transferred
                .Resource
                .GetProperty("codes")
                .GetArrayLength());
    }

    /// <summary>
    /// An Asset type whose codes become unique per source and then across sources; each stage adds one step of that
    /// claim history to the database.
    /// </summary>
    private sealed class ClaimLab : IAsyncDisposable
    {
        private ClaimLab(
            ScimAdapterHost host
        )
        {
            Host = host;
        }

        internal ScimAdapterHost Host { get; }

        internal string OwnedId { get; private set; } = string.Empty;

        internal string IndependentId { get; private set; } = string.Empty;

        internal string ReclaimedId { get; private set; } = string.Empty;

        public ValueTask DisposeAsync() => Host.DisposeAsync();

        internal static async Task<ClaimLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        ) => new(await ScimAdapterHost.StartAsync(database, cancellationToken));

        internal async Task CreateOwnedAsync(
            CancellationToken cancellationToken
        ) => OwnedId = IdOf(
            (await CreateAsync(
                ScimAdapterValues.ClaimLab.Owner,
                ScimAdapterValues.ClaimLab.OriginalType,
                cancellationToken)).Resource);

        /// <summary>Creates the owned asset and claims its codes per source.</summary>
        internal async Task ArrangeClaimedAsync(
            CancellationToken cancellationToken
        )
        {
            await CreateOwnedAsync(cancellationToken);
            await ActivateServerAsync(cancellationToken);
        }

        internal async Task CreateIndependentAsync(
            CancellationToken cancellationToken
        ) => IndependentId = IdOf(
            (await CreateAsync(
                ScimAdapterValues.ClaimLab.Independent,
                ScimAdapterValues.ClaimLab.ServerType,
                cancellationToken)).Resource);

        /// <summary>Adds the same codes in the independent source and recreates the owned asset.</summary>
        internal async Task ArrangeReclaimedAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeClaimedAsync(cancellationToken);
            await CreateIndependentAsync(cancellationToken);
            await DeleteAsync(
                ScimAdapterValues.ClaimLab.Owner,
                ScimAdapterValues.ClaimLab.ServerType,
                OwnedId,
                cancellationToken);

            ReclaimedId = IdOf(
                (await CreateAsync(
                    ScimAdapterValues.ClaimLab.Owner,
                    ScimAdapterValues.ClaimLab.ServerType,
                    cancellationToken)).Resource);
        }

        /// <summary>Attempts the global claim while both sources hold the codes.</summary>
        internal async Task ArrangeRejectedGlobalAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeReclaimedAsync(cancellationToken);
            var rejection = await Record.ExceptionAsync(() => ActivateGlobalAsync(cancellationToken));
            if (rejection is not ScimProtocolException)
            {
                throw new InvalidOperationException("The global claim was not rejected.", rejection);
            }
        }

        /// <summary>Removes the duplicate of the independent source and claims the codes across sources.</summary>
        internal async Task ArrangeGlobalAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeRejectedGlobalAsync(cancellationToken);
            await DeleteAsync(
                ScimAdapterValues.ClaimLab.Independent,
                ScimAdapterValues.ClaimLab.ServerType,
                IndependentId,
                cancellationToken);

            await ActivateGlobalAsync(cancellationToken);
        }

        internal async Task<int> ActivateServerAsync(
            CancellationToken cancellationToken
        )
        {
            await using var scope = Host.CreateScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<EfScimStore<ScimAdapterContext>>()
                .ActivateAttributeUniquenessAsync(
                    ScimAdapterValues.ClaimLab.Owner,
                    new ScimResourceCatalog([ScimAdapterValues.ClaimLab.ServerType]),
                    ScimAdapterValues.ClaimLab.OriginalType.BaseSchema,
                    "codes",
                    (_, _, _, mode) => mode == ScimUniqueness.Server,
                    cancellationToken);
        }

        internal async Task<int> ActivateGlobalAsync(
            CancellationToken cancellationToken
        )
        {
            await using var scope = Host.CreateScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<EfScimStore<ScimAdapterContext>>()
                .ActivateAttributeUniquenessAsync(
                    ScimAdapterValues.ClaimLab.Owner,
                    new ScimResourceCatalog([ScimAdapterValues.ClaimLab.GlobalType]),
                    ScimAdapterValues.ClaimLab.ServerType.BaseSchema,
                    "codes",
                    (_, _, _, mode) => mode == ScimUniqueness.Global,
                    cancellationToken);
        }

        internal async Task<ScimResourceSnapshot> CreateAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            CancellationToken cancellationToken
        )
        {
            await using var writer = Host.CreateScope();

            return await writer
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    scope,
                    type,
                    ScimResourceInputValidator.Parse(ScimAdapterValues.ClaimLab.Codes, type),
                    cancellationToken);
        }

        internal async Task DeleteAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            CancellationToken cancellationToken
        )
        {
            await using var writer = Host.CreateScope();
            await writer
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .DeleteAsync(scope, type, id, null, cancellationToken);
        }
    }
}
