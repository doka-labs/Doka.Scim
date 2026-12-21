namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimCaseDistinctResourceTypesSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimCaseDistinctResourceTypesSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task GetAsync_IdOfTheOtherCaseDistinctCollection_ReturnsNull(
        int databaseLevel,
        int efLevel,
        bool throughUpper
    )
    {
        // Arrange
        await using var badges = await Badges.StartAsync(Server, databaseLevel, efLevel);
        var (type, id) = throughUpper
            ? (badges.Upper, badges.LowerId)
            : (badges.Lower, badges.UpperId);

        // Act
        var found = await badges.Reader.GetAsync(badges.Scope, type, id, TestCancellationToken);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ServerUniqueValueOfTheOtherCaseDistinctCollection_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var badges = await Badges.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => badges.CreateAsync(badges.Scope, badges.Lower, "shared"));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((409, "uniqueness"), (conflict.Status, conflict.ScimType));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ServerUniqueValueOfAnotherInventory_CreatesTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var badges = await Badges.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var created = await badges.CreateAsync(badges.Other, badges.Lower, "shared");

        // Assert
        Assert.Equal(
            "shared",
            created
                .Resource
                .GetProperty("serial")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_IdThroughTheOtherCaseDistinctCollection_Returns404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var badges = await Badges.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => badges.ReplaceAsync(badges.Upper, badges.LowerId, "wrong"));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ThroughItsOwnCollection_ChangesOnlyThatResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var badges = await Badges.StartAsync(Server, databaseLevel, efLevel);

        // Act
        await badges.ReplaceAsync(badges.Lower, badges.LowerId, "changed");

        // Assert
        Assert.Equal("initial", await badges.LabelAsync(badges.Upper, badges.UpperId));
        Assert.Equal("changed", await badges.LabelAsync(badges.Lower, badges.LowerId));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task SearchAsync_OneCaseDistinctCollection_ReturnsOnlyItsResource(
        int databaseLevel,
        int efLevel,
        bool upper
    )
    {
        // Arrange
        await using var badges = await Badges.StartAsync(Server, databaseLevel, efLevel);
        var (type, id) = upper
            ? (badges.Upper, badges.UpperId)
            : (badges.Lower, badges.LowerId);

        // Act
        var page = await badges.Search.SearchAsync(badges.Request(type), TestCancellationToken);

        // Assert
        Assert.Equal(1, page.TotalResults);
        var row = Assert.Single(page.Resources);
        Assert.Equal((id, type.Name), (row.Id, row.ResourceType));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RootOverBothCaseDistinctCollections_ReturnsEachResourceWithItsType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var badges = await Badges.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var root = await badges.Search.SearchAsync(
            [badges.Request(badges.Upper), badges.Request(badges.Lower)],
            TestCancellationToken);

        // Assert
        Assert.Equal(2, root.TotalResults);
        Assert.Equal(
            [("Badge", badges.UpperId), ("badge", badges.LowerId)],
            root
                .Resources
                .Select(row => (row.ResourceType, row.Id))
                .OrderBy(row => row.ResourceType, StringComparer.Ordinal));
    }

    /// <summary>
    /// Two collections whose names differ only in case and share one schema with a server-unique serial; the upper
    /// collection holds serial SHARED and the lower one serial second, both in the same inventory.
    /// </summary>
    private sealed class Badges : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ScimUserNamePreparation _names = new();
        private readonly DbContext _observer;
        private readonly DbContextOptions _options;

        private Badges(
            ScimTestDatabase database
        )
        {
            _database = database;
            _options = database.UseScim(new DbContextOptionsBuilder())
                .Options;

            _observer = new DbContext(_options);
            Reader = Store(_observer);
            Search = new EfScimIdentitySearch<DbContext>(_observer, _names);
            Scope = new ScimProvisioningScope("tenant", "source", "client", referenceTypes: [Upper, Lower]);
            Other = new ScimProvisioningScope("tenant", "another", "client", referenceTypes: [Upper, Lower]);
        }

        internal ScimResourceTypeDefinition Upper { get; } = new(
            "Badge",
            "/Badges",
            ScimCaseDistinctResourceTypesValues.Badges.Schema) { Id = "upper" };

        internal ScimResourceTypeDefinition Lower { get; } = new(
            "badge",
            "/Passes",
            ScimCaseDistinctResourceTypesValues.Badges.Schema) { Id = "lower" };

        internal ScimProvisioningScope Scope { get; }

        internal ScimProvisioningScope Other { get; }

        internal EfScimStore<DbContext> Reader { get; }

        internal EfScimIdentitySearch<DbContext> Search { get; }

        internal string UpperId { get; private set; } = string.Empty;

        internal string LowerId { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await _observer.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<Badges> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var badges = new Badges(await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));
            await badges._observer.Database.EnsureCreatedAsync(TestCancellationToken);
            badges.UpperId = IdOf(await badges.CreateAsync(badges.Scope, badges.Upper, "SHARED"));
            badges.LowerId = IdOf(await badges.CreateAsync(badges.Scope, badges.Lower, "second"));

            return badges;
        }

        /// <summary>Creates a badge with the label initial in a context of its own.</summary>
        internal async Task<ScimResourceSnapshot> CreateAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string serial
        )
        {
            await using var db = new DbContext(_options);

            return await Store(db)
                .CreateAsync(scope, type, Input(type, "initial", serial), TestCancellationToken);
        }

        /// <summary>Replaces the label of a badge with serial second in a context of its own.</summary>
        internal async Task ReplaceAsync(
            ScimResourceTypeDefinition type,
            string id,
            string label
        )
        {
            await using var db = new DbContext(_options);
            await Store(db)
                .ReplaceAsync(Scope, type, id, Input(type, label, "second"), null, TestCancellationToken);
        }

        internal async Task<string?> LabelAsync(
            ScimResourceTypeDefinition type,
            string id
        )
        {
            var snapshot = await Reader.GetAsync(Scope, type, id, TestCancellationToken)
                ?? throw new InvalidOperationException("The badge does not exist.");

            return snapshot
                .Resource
                .GetProperty("label")
                .GetString();
        }

        internal ScimIdentitySearchRequest Request(
            ScimResourceTypeDefinition type
        ) => new(
            Scope,
            type,
            null,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null);

        private static string IdOf(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The badge has no id.");

        private static ScimResourceInput Input(
            ScimResourceTypeDefinition type,
            string label,
            string serial
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimCaseDistinctResourceTypesValues.Badges.Schema.Id },
                    label,
                    serial,
                }),
            type);

        private EfScimStore<DbContext> Store(
            DbContext db
        ) => new(db, _names, TimeProvider.System, []);
    }
}
