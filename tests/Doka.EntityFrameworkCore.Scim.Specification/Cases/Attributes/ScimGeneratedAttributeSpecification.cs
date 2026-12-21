namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimGeneratedAttributeSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimGeneratedAttributeSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_RequiredServerAttributeWithoutAGenerator_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: false);

        // Act
        var error = await Record.ExceptionAsync(()
            => assets.CreateAsync(new ScimProvisioningScope("tenant", "source", "client")));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_RequiredServerAttributeWithoutAGenerator_RollsBackResourceIndexesClaimsAndJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: false);

        // Act
        _ = await Record.ExceptionAsync(()
            => assets.CreateAsync(new ScimProvisioningScope("tenant", "source", "client")));

        // Assert
        await using var check = assets.Provider.CreateAsyncScope();
        var committed = check.ServiceProvider.GetRequiredService<Host>();
        Assert.False(
            await committed
                .Set<ScimResourceRecord>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await committed
                .Set<ScimAttributeRecord>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await committed
                .Set<ScimAttributeClaim>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await committed
                .Set<ScimJournalEntry>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GeneratedAttribute_ReturnsTheServerValueInsteadOfTheSubmittedOne(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: true);

        // Act
        var created = await assets.CreateAsync(ScimGeneratedAttributeValues.Directory);

        // Assert
        Assert.Equal("server-owned", AssignedKey(created));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SameGeneratedValueInTheSameSource_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: true);
        await assets.CreateAsync(ScimGeneratedAttributeValues.Directory);

        // Act
        var error = await Record.ExceptionAsync(() => assets.CreateAsync(ScimGeneratedAttributeValues.Directory));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SameGeneratedValueInAnotherSource_CreatesAnotherResourceWithTheServerValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: true);
        var first = IdOf(await assets.CreateAsync(ScimGeneratedAttributeValues.Directory));
        _ = await Record.ExceptionAsync(() => assets.CreateAsync(ScimGeneratedAttributeValues.Directory));

        // Act
        var other = await assets.CreateAsync(ScimGeneratedAttributeValues.Separate);

        // Assert
        Assert.NotEqual(first, IdOf(other));
        Assert.Equal("server-owned", AssignedKey(other));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SameGeneratedValueInAThirdInventory_StoresOneValueClaimResourceAndJournalEach(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: true);
        await assets.ArrangeTwoSourcesAsync();

        // Act
        await assets.CreateAsync(ScimGeneratedAttributeValues.OtherTenant);

        // Assert
        await using var check = assets.Provider.CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<Host>();
        var values = await db
            .Set<ScimAttributeRecord>()
            .Where(row => row.AttributePath == "assignedKey")
            .Select(row => row.TextValue)
            .ToArrayAsync(TestCancellationToken);

        Assert.Equal(["server-owned", "server-owned", "server-owned"], values);
        Assert.Equal(
            3,
            await db
                .Set<ScimAttributeClaim>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            3,
            await db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            3,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_FreshContext_ReturnsTheStoredServerValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: true);
        var (first, _) = await assets.ArrangeThreeInventoriesAsync();
        await using var check = assets.Provider.CreateAsyncScope();
        var reader = check.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var stored = await reader.GetAsync(
            ScimGeneratedAttributeValues.Directory,
            ScimGeneratedAttributeValues.Asset,
            first,
            TestCancellationToken);

        // Assert
        Assert.NotNull(stored);
        Assert.Equal("server-owned", AssignedKey(stored));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task GetAsync_ResourceOfTheOtherTenant_ReturnsNull(
        int databaseLevel,
        int efLevel,
        bool fromDirectory
    )
    {
        // Arrange
        await using var assets = await AssetHost.StartAsync(Server, databaseLevel, efLevel, generated: true);
        var (first, third) = await assets.ArrangeThreeInventoriesAsync();
        await using var check = assets.Provider.CreateAsyncScope();
        var reader = check.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var stored = fromDirectory
            ? await reader.GetAsync(
                ScimGeneratedAttributeValues.Directory,
                ScimGeneratedAttributeValues.Asset,
                third,
                TestCancellationToken)
            : await reader.GetAsync(
                ScimGeneratedAttributeValues.OtherTenant,
                ScimGeneratedAttributeValues.Asset,
                first,
                TestCancellationToken);

        // Assert
        Assert.Null(stored);
    }

    private static string? AssignedKey(
        ScimResourceSnapshot snapshot
    ) => snapshot
        .Resource
        .GetProperty("assignedKey")
        .GetString();

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The asset has no id.");

    /// <summary>
    /// A host whose asset type requires a unique, server-owned key; the key is generated only when the case
    /// registers the generator. Each operation runs in a service scope of its own.
    /// </summary>
    private sealed class AssetHost : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;

        private AssetHost(
            ScimTestDatabase database,
            bool generated
        )
        {
            _database = database;
            var services = new ServiceCollection();
            services.AddDbContext<Host>(builder => database.UseHost(builder));
            if (generated)
            {
                services.AddScoped<IScimReadOnlyAttributeGenerator<Host>, AssetKey>();
            }

            services.AddScimResourceStore<Host>("Demo_");
            Provider = services.BuildServiceProvider();
        }

        internal ServiceProvider Provider { get; }

        public async ValueTask DisposeAsync()
        {
            await Provider.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<AssetHost> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool generated
        )
        {
            var assets = new AssetHost(
                await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken),
                generated);

            await using var setup = assets.Provider.CreateAsyncScope();
            await setup
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(TestCancellationToken);

            return assets;
        }

        /// <summary>Creates an asset whose client submits its own key.</summary>
        internal async Task<ScimResourceSnapshot> CreateAsync(
            ScimProvisioningScope scope
        )
        {
            await using var write = Provider.CreateAsyncScope();

            return await write
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    scope,
                    ScimGeneratedAttributeValues.Asset,
                    ScimResourceInputValidator.Parse(
                        ("""{"schemas":["urn:example:"""u8
                            + """Asset"],"label":"fixture","assignedKey":"client-supplied"}"""u8).ToArray(),
                        ScimGeneratedAttributeValues.Asset),
                    TestCancellationToken);
        }

        /// <summary>
        /// Creates the directory asset, lets its duplicate fail, and creates the asset of the other source.
        /// </summary>
        internal async Task<string> ArrangeTwoSourcesAsync()
        {
            var first = IdOf(await CreateAsync(ScimGeneratedAttributeValues.Directory));
            _ = await Record.ExceptionAsync(() => CreateAsync(ScimGeneratedAttributeValues.Directory));
            await CreateAsync(ScimGeneratedAttributeValues.Separate);

            return first;
        }

        /// <summary>
        /// Creates the assets of both sources and of the other tenant; returns the first and the last id.
        /// </summary>
        internal async Task<(string First, string Third)> ArrangeThreeInventoriesAsync()
        {
            var first = await ArrangeTwoSourcesAsync();
            var third = IdOf(await CreateAsync(ScimGeneratedAttributeValues.OtherTenant));

            return (first, third);
        }
    }

    private sealed class AssetKey : IScimReadOnlyAttributeGenerator<Host>
    {
        public Task<IReadOnlyDictionary<string, JsonElement>> GenerateAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            JsonElement submitted,
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyDictionary<string, JsonElement>>(
            new Dictionary<string, JsonElement>
            {
                ["/assignedKey"] = JsonSerializer.SerializeToElement("server-owned"),
            });
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
