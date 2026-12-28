using Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;
using Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

[assembly: AssemblyFixture(typeof(PostgreSqlServer))]

namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

/// <summary>
/// One PostgreSQL container for the test assembly; every test case gets its own database. The target is a service
/// of the compose file, PostgreSQL 18 by default, changed with DOKA_SCIM_POSTGRESQL_TARGET.
/// </summary>
public sealed class PostgreSqlServer : IScimConcurrentWriteServer, IAsyncLifetime
{
    private const string DefaultTarget = "postgres18";
    private const int Port = 5432;

    private readonly string _password = DatabaseContainer.NewPassword();
    private PostgreSqlContainer? _container;
    private string? _image;

    private string Tag => DatabaseImages.TagOf(Assert.IsType<string>(_image, exactMatch: false));

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        _image = DatabaseImages.Get(DatabaseImages.TargetFrom("DOKA_SCIM_POSTGRESQL_TARGET", DefaultTarget));
        _container = DatabaseContainer
            .BindToLoopback(
                new PostgreSqlBuilder(_image)
                    .WithUsername("postgres")
                    .WithPassword(_password))
            .Build();

        await _container.StartAsync(cancellationToken);
        await DatabaseContainer.WaitUntilReadyAsync(
            () => new NpgsqlConnection(Connection("postgres")),
            cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    public async Task<ScimTestDatabase> CreateAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var name = $"scim_{Guid.NewGuid():N}";
        await ExecuteAsync($"CREATE DATABASE \"{name}\"", cancellationToken);

        return new PostgreSqlDatabase(this, name, Connection(name), Tag);
    }

    /// <summary>Returns whether the server runs an earlier major version.</summary>
    internal bool IsOlderThan(
        int major
    ) => VersionOf(Tag)
            .Major
        < major;

    /// <summary>Reads the server version from an image tag such as 18.4-trixie.</summary>
    internal static Version VersionOf(
        string tag
    ) => Version.Parse(
        tag
            .Split('-')[0]);

    internal Task DropAsync(
        string name,
        CancellationToken cancellationToken
    ) => ExecuteAsync($"DROP DATABASE \"{name}\" WITH (FORCE)", cancellationToken);

    private async Task ExecuteAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new NpgsqlConnection(Connection("postgres"));
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private string Connection(
        string database
    ) => new NpgsqlConnectionStringBuilder
    {
        Host = Assert.IsType<PostgreSqlContainer>(_container, exactMatch: false)
            .Hostname,
        Port = _container.GetMappedPublicPort(Port),
        Database = database,
        Username = "postgres",
        Password = _password,

        // WHY: Every test case has its own database; pooled connections would keep each of them open on the one
        // server after the case ended.
        Pooling = false,

        // WHY: The speed of the machine must not decide a case; zero waits without a limit.
        Timeout = 0,
        CommandTimeout = 0,
    }.ConnectionString;
}

/// <summary>The PostgreSQL database of one test case.</summary>
internal sealed class PostgreSqlDatabase : ScimTestDatabase
{
    private readonly string _connectionString;
    private readonly string _name;
    private readonly PostgreSqlServer _server;
    private readonly Version _version;

    public PostgreSqlDatabase(
        PostgreSqlServer server,
        string name,
        string connectionString,
        string tag
    )
    {
        _server = server;
        _name = name;
        _connectionString = connectionString;
        Tag = tag;
        _version = PostgreSqlServer.VersionOf(tag);
    }

    public override string Engine => "postgres";

    public override string ConnectionString => _connectionString;

    public override string Tag { get; }

    public override string ProviderName => "Npgsql.EntityFrameworkCore.PostgreSQL";

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder
    ) => builder.UseNpgsql(
        _connectionString,
        options => options
            .SetPostgresVersion(_version)
            .UseScim());

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder,
        DbConnection connection
    ) => builder.UseNpgsql(
        connection,
        options => options
            .SetPostgresVersion(_version)
            .UseScim());

    public override DbContextOptionsBuilder UseScim(
        DbContextOptionsBuilder builder,
        string tablePrefix = ""
    ) => builder.UseScimPostgreSql(_connectionString, tablePrefix, _version);

    public override DbContextOptionsBuilder UseSafeMigrations(
        DbContextOptionsBuilder builder
    ) => builder.UsePostgreSqlSafeMigrations();

    public override DbConnection CreateScimConnection() => new NpgsqlConnection(_connectionString);

    public override DbContextOptionsBuilder UseScimConnection(
        DbContextOptionsBuilder builder,
        DbConnection connection,
        string tablePrefix = ""
    ) => builder.UseScimPostgreSqlConnection(connection, tablePrefix, _version);

    public override bool IsForeignKeyViolation(
        Exception exception
    ) => exception is PostgresException { SqlState: "23503" };

    public override bool IsUniqueViolation(
        Exception exception
    ) => exception is PostgresException { SqlState: "23505" };

    public override bool IsLockFailure(
        Exception exception
    ) => exception is PostgresException { SqlState: "40P01" or "55P03" };

    public override bool LimitsRows(
        string sql
    ) => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase);

    public override string QuoteIdentifier(
        string name
    ) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    public override async Task RejectUpdatesAsync(
        string table,
        string column,
        string message,
        CancellationToken cancellationToken
    )
    {
        var name = QuoteIdentifier($"Reject_{table}_{column}");

        // WHY: A trigger of this engine calls a function, so the rejection needs both.
        await ExecuteAsync(
            $"""
            CREATE FUNCTION {name}() RETURNS trigger LANGUAGE plpgsql AS $reject$
            BEGIN
                RAISE EXCEPTION USING MESSAGE = '{message.Replace("'", "''", StringComparison.Ordinal)}';
            END
            $reject$
            """,
            cancellationToken);

        await ExecuteAsync(
            $"""
            CREATE TRIGGER {name} BEFORE UPDATE OF {QuoteIdentifier(column)} ON {QuoteIdentifier(table)}
            FOR EACH ROW EXECUTE FUNCTION {name}()
            """,
            cancellationToken);
    }

    public override async Task<IReadOnlyList<string>> ListTablesAsync(
        CancellationToken cancellationToken
    ) => (await ReadAsync(
            """
            SELECT table_name::text FROM information_schema.tables
            WHERE table_schema = current_schema() AND table_type = 'BASE TABLE'
            """,
            table: null,
            cancellationToken))
        .Select(row => row[0])
        .ToArray();

    public override async Task<IReadOnlyList<(string Column, string ReferencedTable, string ReferencedColumn)>>
        ListForeignKeysAsync(
            string table,
            CancellationToken cancellationToken
        ) => (await ReadAsync(
            """
            SELECT a.attname::text, r.relname::text, f.attname::text
            FROM pg_constraint AS c
            JOIN pg_class AS t ON t.oid = c.conrelid
            JOIN pg_namespace AS n ON n.oid = t.relnamespace
            JOIN pg_class AS r ON r.oid = c.confrelid
            CROSS JOIN LATERAL unnest(c.conkey, c.confkey) AS k(child, parent)
            JOIN pg_attribute AS a ON a.attrelid = c.conrelid AND a.attnum = k.child
            JOIN pg_attribute AS f ON f.attrelid = c.confrelid AND f.attnum = k.parent
            WHERE c.contype = 'f' AND t.relname = @table AND n.nspname = current_schema()
            """,
            table,
            cancellationToken))
        .Select(row => (row[0], row[1], row[2]))
        .ToArray();

    // WHY: The test that created the database may already be canceled; the database is removed regardless.
    public override async ValueTask DisposeAsync() => await _server.DropAsync(_name, CancellationToken.None);
}

public sealed class PostgreSqlRelationalKeyTests : RelationalKeySpecification<PostgreSqlServer>
{
    public PostgreSqlRelationalKeyTests(
        PostgreSqlServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class PostgreSqlScimAdapterTests : ScimAdapterSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAdapterTests(
        PostgreSqlServer server
    ) : base(server) { }

    [Fact]
    public void UseScimPostgreSql_TypedHostBuilder_ReturnsTheHostBuilderWithThePrefixedModel()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<ScimAdapterContext>();

        // Act
        var configured = builder.UseScimPostgreSql("Host=localhost", "Org_");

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
}

public sealed class PostgreSqlScimFdoDeliveryTests : ScimFdoDeliverySpecification<PostgreSqlServer>
{
    public PostgreSqlScimFdoDeliveryTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimManufacturerTests : ScimManufacturerSpecification<PostgreSqlServer>
{
    public PostgreSqlScimManufacturerTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimMembershipPrefixTests : ScimMembershipPrefixSpecification<PostgreSqlServer>
{
    public PostgreSqlScimMembershipPrefixTests(
        PostgreSqlServer server
    ) : base(server) { }
}
