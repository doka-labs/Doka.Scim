using Doka.Scim.Accounts;
using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// The store in a database whose default character set is latin1. The adapter declares utf8mb4 for its own tables,
/// so the store does not depend on the default of the database or the server.
/// </summary>
public sealed class MySqlLatin1DatabaseTests
{
    private const string HostTable = "HostNotes";

    // WHY: A fullwidth letter has no latin1 encoding, so a latin1 column rejects it.
    private static readonly string s_fullwidthName = (char)0xFF21 + "lice";

    private static readonly ScimProvisioningScope s_scope = new("tenant", "idp", "administrator");

    private readonly MySqlServer _server;

    public MySqlLatin1DatabaseTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task EnsureCreatedAsync_DatabaseDefaultIsLatin1_CreatesEveryScimTableWithUtf8mb4()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_tables");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();

        // Act
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        var tables = await ReadTableCollationsAsync(db, cancellationToken);
        var owned = tables
            .Where(table => table.Key != HostTable)
            .ToArray();

        Assert.NotEmpty(owned);
        Assert.All(owned, table => Assert.StartsWith("utf8mb4_", table.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task EnsureCreatedAsync_DatabaseDefaultIsLatin1_CreatesNoLatin1ColumnInAScimTable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_columns");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();

        // Act
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        var columns = await db
            .Database
            .SqlQuery<string>(
                $"""
                SELECT CONCAT(TABLE_NAME, '.', COLUMN_NAME, '=', CHARACTER_SET_NAME) AS Value
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME <> {HostTable} AND CHARACTER_SET_NAME IS NOT NULL
                """)
            .ToArrayAsync(cancellationToken);

        Assert.NotEmpty(columns);
        Assert.DoesNotContain(columns, column => column.EndsWith("=latin1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EnsureCreatedAsync_ReceiverContextInLatin1Database_CreatesTheReceiptTablesWithUtf8mb4()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_receiver");
        await database.StartAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReceiverContext>()
            .UseMySql(database.GetConnectionString(), _server.Version)
            .Options;

        await using var db = new ReceiverContext(options);

        // Act
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        var tables = await ReadTableCollationsAsync(db, cancellationToken);
        Assert.Equal(
            ["Receiver_ScimTargetFences", "Receiver_ScimTargetProofs"],
            tables.Keys.Order(StringComparer.Ordinal));

        Assert.All(tables, table => Assert.StartsWith("utf8mb4_", table.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task EnsureCreatedAsync_DatabaseDefaultIsLatin1_LeavesTheHostTableOnTheDatabaseDefault()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_host");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();

        // Act
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // Assert
        var tables = await ReadTableCollationsAsync(db, cancellationToken);
        Assert.StartsWith("latin1_", tables[HostTable], StringComparison.Ordinal);
    }

    [Fact]
    public async Task MigrateAsync_AccountSampleInLatin1Database_CreatesNoLatin1ColumnInItsScimTables()
    {
        // Arrange
        Assert.SkipUnless(MySqlServer.IsMariaDb, "The account sample targets MariaDB only.");
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_migrate");
        await database.StartAsync(cancellationToken);
        await using var host = new ServiceCollection()
            .AddQuickstartAccounts(database.GetConnectionString(), null)
            .BuildServiceProvider();

        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<AccountContext>();

        // Act
        await db.Database.MigrateAsync(cancellationToken);

        // Assert
        var columns = await db
            .Database
            .SqlQuery<string>(
                $"""
                SELECT CONCAT(TABLE_NAME, '.', COLUMN_NAME, '=', CHARACTER_SET_NAME) AS Value
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                    AND LEFT(TABLE_NAME, 10) = 'MyApp_Scim'
                    AND CHARACTER_SET_NAME IS NOT NULL
                """)
            .ToArrayAsync(cancellationToken);

        Assert.NotEmpty(columns);
        Assert.DoesNotContain(columns, column => column.EndsWith("=latin1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateUserAsync_FullwidthUserNameInLatin1Database_StoresTheUserName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_create");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var store = session.ServiceProvider.GetRequiredService<EfScimStore<Latin1Context>>();

        // Act
        var created = await store.CreateUserAsync(s_scope, new ScimUserCreate(s_fullwidthName), cancellationToken);

        // Assert
        var stored = await store.GetAsync(s_scope, ScimIdentityResourceTypes.User, created.Id, cancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(
            s_fullwidthName,
            stored
                .Resource
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task SearchAsync_UserNameFilterInLatin1Database_ReturnsOnlyTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_search");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var store = session.ServiceProvider.GetRequiredService<EfScimStore<Latin1Context>>();
        var wanted = await store.CreateUserAsync(s_scope, new ScimUserCreate("alice"), cancellationToken);
        await store.CreateUserAsync(s_scope, new ScimUserCreate("bob"), cancellationToken);
        if (!ScimFilterParser.TryParse("userName eq \"alice\"", out var filter, out _))
        {
            throw new InvalidOperationException("The arranged filter does not parse.");
        }

        var search = new EfScimIdentitySearch<Latin1Context>(db, new ScimUserNamePreparation());
        var request = new ScimIdentitySearchRequest(
            s_scope,
            ScimIdentityResourceTypes.User,
            filter,
            null,
            false,
            1,
            10,
            false,
            null,
            (_, _) => true,
            null);

        // Act
        var page = await search.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Equal(
            wanted.Id,
            Assert.Single(page.Resources)
                .Id);
    }

    [Fact]
    public async Task ReadAsync_ResourceHistoryInLatin1Database_ReturnsTheRevisionOfTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_journal");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var store = session.ServiceProvider.GetRequiredService<EfScimStore<Latin1Context>>();
        var created = await store.CreateUserAsync(s_scope, new ScimUserCreate("alice"), cancellationToken);
        var journal = session.ServiceProvider.GetRequiredService<IScimJournal>();

        // Act
        var page = await journal.ReadAsync(
            s_scope,
            ScimIdentityResourceTypes.User.Name,
            created.Id,
            0,
            10,
            null,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(
            1L,
            Assert.Single(page.Entries)
                .Revision);
    }

    [Fact]
    public async Task ChangeAsync_ConflictingGroupNamesInLatin1Database_ReportsBothGroups()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_entra");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var store = session.ServiceProvider.GetRequiredService<EfScimStore<Latin1Context>>();
        var first = await CreateGroupAsync(store, "Stra" + (char)0xDF + "e", cancellationToken);
        var second = await CreateGroupAsync(store, "STRASSE", cancellationToken);
        var profiles = session.ServiceProvider.GetRequiredService<EfScimEntraProfiles<Latin1Context>>();

        // Act
        var change = await profiles.ChangeAsync(s_scope, "entra", 0, true, cancellationToken);

        // Assert
        Assert.False(change.Accepted);
        Assert.Equal(
            new[] { first, second }.Order(StringComparer.Ordinal),
            change
                .Conflicts
                .Where(conflict => conflict.Rule == ScimEntraConflict.GroupDisplayName)
                .Select(conflict => conflict.ResourceId)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task PendingActivationAsync_UserWithoutLinkInLatin1Database_ReturnsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_activation");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var unmapped = session.ServiceProvider.GetRequiredService<EfScimStore<Latin1Context>>();
        var user = await unmapped.CreateUserAsync(s_scope, new ScimUserCreate("alice"), cancellationToken);
        var administration = CreateAdministration(db, generation: 1);

        // Act
        var pending = await administration.PendingActivationAsync(s_scope, "target", 10, cancellationToken);

        // Assert
        Assert.Equal(
            user.Id,
            Assert.Single(pending)
                .UserId);
    }

    [Fact]
    public async Task PendingUnboundGenerationAsync_LinkOfEarlierGenerationInLatin1Database_ReturnsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateLatin1Database("latin1_unbound");
        await database.StartAsync(cancellationToken);
        await using var host = BuildHost(database);
        await using var session = host.CreateAsyncScope();
        var db = session.ServiceProvider.GetRequiredService<Latin1Context>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var earlier = CreateMapping(generation: 1);
        var mapped = new EfScimStore<Latin1Context>(
            db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            [earlier],
            [earlier]);

        var user = await mapped.CreateUserAsync(s_scope, new ScimUserCreate("alice"), cancellationToken);
        var administration = CreateAdministration(db, generation: 2);

        // Act
        var pending = await administration.PendingUnboundGenerationAsync(s_scope, "target", 10, cancellationToken);

        // Assert
        Assert.Equal(
            user.Id,
            Assert.Single(pending)
                .UserId);
    }

    private ServiceProvider BuildHost(
        MySqlDatabase database
    )
    {
        var services = new ServiceCollection();
        services.AddSingleton<ScimJournalPolicy>(new OpenJournal());
        services.AddSingleton<IScimEntraProfileAuthority>(new OpenAuthority());
        services.AddDbContext<Latin1Context>(options => options.UseScimMySql(
            database.GetConnectionString(),
            "Latin_",
            _server.Version));

        services.AddScimResourceStore<Latin1Context>();

        return services.BuildServiceProvider();
    }

    private static async Task<Dictionary<string, string>> ReadTableCollationsAsync(
        DbContext db,
        CancellationToken cancellationToken
    )
    {
        var rows = await db
            .Database
            .SqlQuery<string>(
                $"""
                SELECT CONCAT(TABLE_NAME, '=', TABLE_COLLATION) AS Value
                FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE'
                """)
            .ToArrayAsync(cancellationToken);

        return rows
            .Select(row => row.Split('='))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
    }

    private static async Task<string> CreateGroupAsync(
        EfScimStore<Latin1Context> store,
        string displayName,
        CancellationToken cancellationToken
    )
    {
        var type = ScimIdentityResourceTypes.Group;
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                displayName,
            });

        var row = await store.CreateAsync(
            s_scope,
            type,
            ScimResourceInputValidator.Parse(body, type),
            cancellationToken);

        return Assert.IsType<string>(
            row
                .Resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private static ScimAccountMapping<Latin1Context> CreateMapping(
        int generation
    ) => new(
        new ScimAccountPolicy(s_scope.TenantId, "target", generation, null, []),
        new UnmatchedAccounts(),
        TimeProvider.System);

    private static ScimAccountAdministration<Latin1Context> CreateAdministration(
        Latin1Context db,
        int generation
    )
    {
        var mapping = CreateMapping(generation);
        var store = new EfScimStore<Latin1Context>(
            db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            [mapping],
            [mapping]);

        return new ScimAccountAdministration<Latin1Context>(store, [mapping]);
    }

    private sealed class Latin1Context : DbContext
    {
        public Latin1Context(
            DbContextOptions<Latin1Context> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            var notes = modelBuilder.Entity<HostNote>();
            notes.ToTable(HostTable);
            notes.HasKey(note => note.Id);
            notes
                .Property(note => note.Text)
                .HasMaxLength(64);
        }
    }

    /// <summary>A target application that maps only the receipts of the deliveries it receives.</summary>
    private sealed class ReceiverContext : DbContext
    {
        public ReceiverContext(
            DbContextOptions<ReceiverContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder.AddScimTargetReceipts("Receiver_");
    }

    // WHY: Entity Framework materializes the entity and sets every member.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class HostNote
    {
        public int Id { get; init; }
        public required string Text { get; init; }
    }

    private sealed class OpenJournal : ScimJournalPolicy
    {
        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction action,
            string? resourceType,
            string? resourceId
        ) => true;
    }

    private sealed class OpenAuthority : IScimEntraProfileAuthority
    {
        public bool CanManage(
            ScimProvisioningScope administrator,
            string connectionId
        ) => true;

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimEntraConflict rule,
            string resourceId
        ) => true;

        public string DescribeWriteConflict(
            ScimEntraConflict rule
        ) => "Conflict.";
    }

    private sealed class UnmatchedAccounts : IScimAccountHost<Latin1Context>
    {
        public Task<ScimAccountIdentity?> ResolveAsync(
            Latin1Context db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAccountIdentity?>(null);

        public Task<ScimLocalAccount> ReadAsync(
            Latin1Context db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task AuthorizeAsync(
            Latin1Context db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task ApplyAsync(
            Latin1Context db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();
    }
}
