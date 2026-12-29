using Doka.EntityFrameworkCore.SafeMigrations.Sqlite;
using Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

[assembly: AssemblyFixture(typeof(SqliteServer))]

namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

/// <summary>
/// SQLite runs inside the test process, so there is no container to start; every test case gets its own database
/// file in its own temporary directory.
/// </summary>
public sealed class SqliteServer : IScimDatabaseServer
{
    public Task<ScimTestDatabase> CreateAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    ) => Task.FromResult<ScimTestDatabase>(new SqliteDatabase(Directory.CreateTempSubdirectory("doka-scim-")));
}

/// <summary>The SQLite database file of one test case.</summary>
internal sealed class SqliteDatabase : ScimTestDatabase
{
    private readonly DirectoryInfo _directory;

    public SqliteDatabase(
        DirectoryInfo directory
    )
    {
        _directory = directory;
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "scim.db"),
            ForeignKeys = true,

            // WHY: A pooled connection would keep the file open, and the directory could not be deleted.
            Pooling = false,

            // WHY: SQLite repeats a command against a locked file until this timeout, and the speed of the machine
            // must not decide a case; zero repeats without a limit.
            DefaultTimeout = 0,
        }.ConnectionString;
    }

    public override string Engine => "sqlite";

    public override string ConnectionString { get; }

    public override string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder
    ) => builder.UseSqlite(ConnectionString, options => options.UseScim());

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder,
        DbConnection connection
    ) => builder.UseSqlite(connection, options => options.UseScim());

    public override DbContextOptionsBuilder UseScim(
        DbContextOptionsBuilder builder,
        string tablePrefix = ""
    ) => builder.UseScimSqlite(ConnectionString, tablePrefix);

    public override DbContextOptionsBuilder UseSafeMigrations(
        DbContextOptionsBuilder builder
    ) => builder.UseSqliteSafeMigrations();

    public override DbConnection CreateScimConnection() => new SqliteConnection(ConnectionString);

    public override DbContextOptionsBuilder UseScimConnection(
        DbContextOptionsBuilder builder,
        DbConnection connection,
        string tablePrefix = ""
    ) => builder.UseScimSqliteConnection(connection, tablePrefix);

    public override bool IsForeignKeyViolation(
        Exception exception
    ) => exception is SqliteException { SqliteExtendedErrorCode: 787 };

    public override bool IsUniqueViolation(
        Exception exception
    ) => exception is SqliteException { SqliteExtendedErrorCode: 2067 or 1555 };

    // WHY: SQLite reports a lock it could not get within the busy timeout as SQLITE_BUSY or SQLITE_LOCKED and
    // has no deadlock detection of its own.
    public override bool IsLockFailure(
        Exception exception
    ) => exception is SqliteException { SqliteErrorCode: 5 or 6 };

    public override bool LimitsRows(
        string sql
    ) => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase);

    public override string QuoteIdentifier(
        string name
    ) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    public override Task RejectUpdatesAsync(
        string table,
        string column,
        string message,
        CancellationToken cancellationToken
    ) => ExecuteAsync(
        $"""
        CREATE TRIGGER {QuoteIdentifier($"Reject_{table}_{column}")}
        BEFORE UPDATE OF {QuoteIdentifier(column)} ON {QuoteIdentifier(table)}
        BEGIN SELECT RAISE(ABORT, '{message.Replace("'", "''", StringComparison.Ordinal)}'); END;
        """,
        cancellationToken);

    public override async Task<IReadOnlyList<string>> ListTablesAsync(
        CancellationToken cancellationToken
    ) => (await ReadAsync(
            "SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT GLOB 'sqlite_*'",
            table: null,
            cancellationToken))
        .Select(row => row[0])
        .ToArray();

    public override async Task<IReadOnlyList<(string Column, string ReferencedTable, string ReferencedColumn)>>
        ListForeignKeysAsync(
            string table,
            CancellationToken cancellationToken
        ) => (await ReadAsync(
            "SELECT \"from\", \"table\", \"to\" FROM pragma_foreign_key_list(@table)",
            table,
            cancellationToken))
        .Select(row => (row[0], row[1], row[2]))
        .ToArray();

    public override ValueTask DisposeAsync()
    {
        _directory.Delete(recursive: true);
        return ValueTask.CompletedTask;
    }
}

public sealed class SqliteRelationalKeyTests : RelationalKeySpecification<SqliteServer>
{
    public SqliteRelationalKeyTests(
        SqliteServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class SqliteScimAdapterTests : ScimAdapterSpecification<SqliteServer>
{
    public SqliteScimAdapterTests(
        SqliteServer server
    ) : base(server) { }

    [Theory]
    [InlineData("sqlite")]
    public void UseScimSqlite_TypedHostBuilder_ReturnsTheHostBuilderWithThePrefixedModel(
        string engine
    )
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<ScimAdapterContext>();

        // Act
        var configured = engine switch
        {
            "sqlite" => builder.UseScimSqlite("Data Source=:memory:", "Org_"),
            _ => throw new ArgumentOutOfRangeException(nameof(engine)),
        };

        // Assert
        Assert.Same(builder, configured);
        using var db = new ScimAdapterContext(configured.Options);
        Assert.Equal(
            "Org_ScimUsers",
            db
                .Model
                .FindEntityType(typeof(ScimUser))
                ?.GetTableName());
    }

    [Fact]
    public async Task RaceAsync_CycleOnSharedMemory_LinksTheUserDirectlyAndIndirectly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var memory = await SharedMemory.OpenAsync(cancellationToken);
        var lab = await ScimConcurrentCycleLab.StartAsync(memory.Options, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var membership = await lab.ReadMembershipAsync();
        Assert.Equal(3, membership.Count);
        Assert.Equal("direct", membership[lab.First]);
        Assert.Equal("indirect", membership[lab.Second]);
        Assert.Equal("direct", membership[lab.Independent]);
    }

    [Fact]
    public async Task RaceAsync_CycleOnSharedMemory_StoresOneStructuralPathPerMembership()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var memory = await SharedMemory.OpenAsync(cancellationToken);
        var lab = await ScimConcurrentCycleLab.StartAsync(memory.Options, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var membership = await lab.ReadMembershipAsync();
        Assert.Equal(
            membership.ToDictionary(entry => entry.Key, entry => entry.Value == "direct", StringComparer.Ordinal),
            await lab.ReadPathsAsync());
    }

    /// <summary>A shared in-memory SQLite database that lives while its anchor connection is open.</summary>
    private sealed class SharedMemory : IAsyncDisposable
    {
        private readonly SqliteConnection _anchor;

        private SharedMemory(
            SqliteConnection anchor,
            DbContextOptions options
        )
        {
            _anchor = anchor;
            Options = options;
        }

        internal DbContextOptions Options { get; }

        public ValueTask DisposeAsync() => _anchor.DisposeAsync();

        internal static async Task<SharedMemory> OpenAsync(
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnectionStringBuilder
            {
                DataSource = Guid
                    .NewGuid()
                    .ToString("N"),
                Mode = SqliteOpenMode.Memory,
                Cache = SqliteCacheMode.Shared,
                ForeignKeys = true,
                Pooling = false,
                DefaultTimeout = 0,
            }.ConnectionString;

            var anchor = new SqliteConnection(connection);
            await anchor.OpenAsync(cancellationToken);
            var options = new DbContextOptionsBuilder().UseScimSqlite(connection, "Org_")
                .Options;

            await using var schema = new DbContext(options);
            await schema.Database.EnsureCreatedAsync(cancellationToken);

            return new SharedMemory(anchor, options);
        }
    }
}
