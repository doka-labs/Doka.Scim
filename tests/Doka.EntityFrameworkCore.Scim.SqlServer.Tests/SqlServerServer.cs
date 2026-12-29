using Doka.EntityFrameworkCore.SafeMigrations.SqlServer;
using Doka.EntityFrameworkCore.Scim.SqlServer.Tests;
using Xunit.Sdk;

[assembly: AssemblyFixture(typeof(SqlServerServer))]

namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

/// <summary>
/// One SQL Server container for the test assembly; every test case gets its own database with the compatibility
/// level of its theory row. The target is a service of the compose file, SQL Server 2025 by default, changed with
/// DOKA_SCIM_SQLSERVER_TARGET.
/// </summary>
public sealed class SqlServerServer : IScimConcurrentWriteServer, IAsyncDisposable
{
    private const string DefaultTarget = "sqlserver2025";
    private const int Port = 1433;
    private readonly string _password = DatabaseContainer.NewPassword();
    private readonly IMessageSink _reports;

    private readonly SemaphoreSlim _start = new(1, 1);
    private MsSqlContainer? _container;
    private SqlServerStallWatch? _watch;

    /// <param name="reports">Receives what the watch over the server reports while the cases run.</param>
    public SqlServerServer(
        IMessageSink reports
    )
    {
        _reports = reports;
    }

    /// <summary>Gets the test target of this run.</summary>
    internal static string Target { get; } = DatabaseImages.TargetFrom("DOKA_SCIM_SQLSERVER_TARGET", DefaultTarget);

    public async ValueTask DisposeAsync()
    {
        if (_watch is not null)
        {
            await _watch.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }

        _start.Dispose();
    }

    /// <summary>
    /// Gets the pairs of database compatibility level and Entity Framework level this run covers: by default the
    /// highest pair of the target. DOKA_SCIM_SQLSERVER_LINE, written as database level and Entity Framework level
    /// such as <c>160/150</c>, selects another pair, and <c>all</c> selects every pair.
    /// </summary>
    /// <exception cref="InvalidOperationException">The selected pair is not a pair of the target.</exception>
    public static IEnumerable<TheoryDataRow<int, int>> Lines
    {
        get
        {
            // WHY: The database level reaches up to the level the engine introduced, and Entity Framework never
            // generates SQL for a higher level than the database has.
            var max = Target switch { "sqlserver2019" => 150, "sqlserver2022" => 160, _ => 170 };
            List<(int DatabaseLevel, int EfLevel)> lines = [];
            for (var databaseLevel = 150; databaseLevel <= max; databaseLevel += 10)
            {
                for (var efLevel = 150; efLevel <= databaseLevel; efLevel += 10)
                {
                    lines.Add((databaseLevel, efLevel));
                }
            }

            // WHY: Every pair repeats the whole suite, so a run without a selection takes one pair. CI names each
            // pair in jobs of its own; a pair outside the target must fail the run instead of leaving it without
            // database cases.
            var selected = Environment.GetEnvironmentVariable("DOKA_SCIM_SQLSERVER_LINE");
            if (string.IsNullOrEmpty(selected))
            {
                selected = FormattableString.Invariant($"{max}/{max}");
            }

            if (selected != "all")
            {
                lines = lines
                    .Where(line => selected == FormattableString.Invariant($"{line.DatabaseLevel}/{line.EfLevel}"))

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToList();

                if (lines.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"DOKA_SCIM_SQLSERVER_LINE {selected} is not a line of the target {Target}.");
                }
            }

            return lines
                .Select(line => new TheoryDataRow<int, int>(line.DatabaseLevel, line.EfLevel))
                .ToList();
        }
    }

    public async Task<ScimTestDatabase> CreateAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        RequireSupportedHost();
        var container = await StartAsync(cancellationToken);
        var name = $"scim_{Guid.NewGuid():N}";
        await CreateDatabaseAsync(container, name, cancellationToken);
        await ExecuteAsync(
            container,
            databaseLevel switch
            {
                150 => $"ALTER DATABASE [{name}] SET COMPATIBILITY_LEVEL = 150",
                160 => $"ALTER DATABASE [{name}] SET COMPATIBILITY_LEVEL = 160",
                170 => $"ALTER DATABASE [{name}] SET COMPATIBILITY_LEVEL = 170",
                _ => throw new ArgumentOutOfRangeException(nameof(databaseLevel)),
            },
            cancellationToken);

        return new SqlServerDatabase(
            this,
            name,
            Connection(container, name),
            DatabaseImages.TagOf(DatabaseImages.Get(Target)),
            databaseLevel,
            efLevel);
    }

    internal Task DropAsync(
        string name,
        CancellationToken cancellationToken
    ) => ExecuteAsync(
        Assert.IsType<MsSqlContainer>(_container, exactMatch: false),
        $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]",
        cancellationToken);

    private static void RequireSupportedHost()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64,
            "SQL Server tests run on a native Linux x64 host.");

        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DOKA_SCIM_SQLSERVER_ACCEPT_EULA") == "Y",
            "The SQL Server Developer test operator must accept the SQL Server container EULA for this run.");
    }

    // WHY: The cases without a database must run on every host, so the container does not start with the
    // assembly; the first case that needs a database starts it after the host and license checks.
    private async Task<MsSqlContainer> StartAsync(
        CancellationToken cancellationToken
    )
    {
        await _start.WaitAsync(cancellationToken);
        try
        {
            if (_container is not null)
            {
                return _container;
            }

            var container = DatabaseContainer
                .BindToLoopback(
                    new MsSqlBuilder(DatabaseImages.Get(Target))
                        .WithPassword(_password)
                        .WithEnvironment("MSSQL_PID", "Developer"))
                .Build();

            await container.StartAsync(cancellationToken);

            var master = Connection(container, "master");

            // WHY: A starting server may never answer an attempt, so each attempt ends after a while and the next one
            // finds the started server; the number of attempts has no limit.
            var attempt = new SqlConnectionStringBuilder(master) { ConnectTimeout = 15 }.ConnectionString;
            await DatabaseContainer.WaitUntilReadyAsync(() => new SqlConnection(attempt), cancellationToken);
            _container = container;
            _watch = SqlServerStallWatch.Start(master, _reports);

            return container;
        }
        finally
        {
            _start.Release();
        }
    }

    // WHY: A failed CREATE DATABASE can reach the client without its cause. The log of the server may name it and is
    // lost with the container.
    private async Task CreateDatabaseAsync(
        MsSqlContainer container,
        string name,
        CancellationToken cancellationToken
    )
    {
        var started = DateTime.UtcNow;
        try
        {
            await ExecuteAsync(container, $"CREATE DATABASE [{name}]", cancellationToken);
        }
        catch (SqlException failure)
        {
            var (output, errors) = await container.GetLogsAsync(
                started,
                timestampsEnabled: false,
                ct: CancellationToken.None);

            var numbers = failure
                .Errors
                .Cast<SqlError>()
                .Select(error => FormattableString.Invariant($"{error.Number} (state {error.State})"));

            throw new InvalidOperationException(
                $"The server did not create {name}. Errors: {string.Join(", ", numbers)}. "
                + $"State: {await ReadStateAsync(container)}. Its log since the attempt:\n{output}\n{errors}",
                failure);
        }
    }

    // WHY: CREATE DATABASE copies model, so it fails while another session uses model or when the volume is full.
    // https://learn.microsoft.com/sql/relational-databases/errors-events/mssqlserver-1807-database-engine-error
    private async Task<string> ReadStateAsync(
        MsSqlContainer container
    )
    {
        try
        {
            await using var connection = new SqlConnection(Connection(container, "master"));
            await connection.OpenAsync(CancellationToken.None);
            await using var command = connection.CreateCommand();
            command.CommandText = """
            SELECT CONCAT(
                (SELECT COUNT(*) FROM sys.databases), ' databases, ',
                (SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = 'DATABASE'
                    AND resource_database_id = DB_ID('model')), ' locks on model, ',
                (SELECT MIN(available_bytes) / 1048576 FROM sys.dm_os_volume_stats(DB_ID('master'), 1)),
                ' MB free')
            """;

            var state = await command.ExecuteScalarAsync(CancellationToken.None);

            return state as string ?? "unknown";
        }
        catch (SqlException error)
        {
            return FormattableString.Invariant($"not readable, error {error.Number}");
        }
    }

    private async Task ExecuteAsync(
        MsSqlContainer container,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new SqlConnection(Connection(container, "master"));
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private string Connection(
        MsSqlContainer container,
        string database
    ) => new SqlConnectionStringBuilder
    {
        DataSource = FormattableString.Invariant($"{container.Hostname},{container.GetMappedPublicPort(Port)}"),
        InitialCatalog = database,
        UserID = "sa",
        Password = _password,
        TrustServerCertificate = true,

        // WHY: Every test case has its own database; pooled connections would keep each of them open on the one
        // server after the case ended.
        Pooling = false,

        // WHY: SqlClient opens only as many unpooled connections at once as the host has processors. By default it
        // repeats a failed login after ten seconds and keeps its slot meanwhile, even when the caller has cancelled
        // the open. A worker that a case stops while it opens a connection to its dropped database would then block
        // the opens of every other case for these seconds.
        // https://learn.microsoft.com/dotnet/api/microsoft.data.sqlclient.sqlconnectionstringbuilder.connectretrycount
        ConnectRetryCount = 0,

        // WHY: The speed of the machine must not decide a case. SqlClient also counts the wait for a free slot against
        // the connect timeout; zero waits without a limit.
        // https://learn.microsoft.com/dotnet/api/microsoft.data.sqlclient.sqlconnectionstringbuilder.connecttimeout
        ConnectTimeout = 0,
        CommandTimeout = 0,
    }.ConnectionString;
}

/// <summary>The SQL Server database of one test case.</summary>
internal sealed class SqlServerDatabase : ScimTestDatabase
{
    private readonly string _connectionString;
    private readonly int _efLevel;
    private readonly string _name;
    private readonly SqlServerServer _server;

    public SqlServerDatabase(
        SqlServerServer server,
        string name,
        string connectionString,
        string tag,
        int databaseLevel,
        int efLevel
    )
    {
        _server = server;
        _name = name;
        _connectionString = connectionString;
        Tag = tag;
        DatabaseLevel = databaseLevel;
        _efLevel = efLevel;
    }

    public override string Engine => "sqlserver";

    public override string ConnectionString => _connectionString;

    public override string Tag { get; }

    public override int DatabaseLevel { get; }

    public override int EfLevel => _efLevel;

    public override string ProviderName => "Microsoft.EntityFrameworkCore.SqlServer";

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder
    ) => builder.UseSqlServer(
        _connectionString,
        options => options
            .UseCompatibilityLevel(_efLevel)
            .UseScim());

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder,
        DbConnection connection
    ) => builder.UseSqlServer(
        connection,
        options => options
            .UseCompatibilityLevel(_efLevel)
            .UseScim());

    public override DbContextOptionsBuilder UseScim(
        DbContextOptionsBuilder builder,
        string tablePrefix = ""
    ) => builder.UseScimSqlServer(_connectionString, tablePrefix, _efLevel);

    public override DbContextOptionsBuilder UseSafeMigrations(
        DbContextOptionsBuilder builder
    ) => builder.UseSqlServerSafeMigrations();

    public override DbConnection CreateScimConnection() => new SqlConnection(_connectionString);

    public override DbContextOptionsBuilder UseScimConnection(
        DbContextOptionsBuilder builder,
        DbConnection connection,
        string tablePrefix = ""
    ) => builder.UseScimSqlServerConnection(connection, tablePrefix, _efLevel);

    public override bool IsForeignKeyViolation(
        Exception exception
    ) => exception is SqlException { Number: 547 };

    public override bool IsUniqueViolation(
        Exception exception
    ) => exception is SqlException { Number: 2627 or 2601 };

    public override bool IsLockFailure(
        Exception exception
    ) => exception is SqlException { Number: 1205 or 1222 };

    // WHY: This engine has no LIMIT clause; EF Core renders Take as TOP and Skip with Take as OFFSET and FETCH.
    // https://learn.microsoft.com/en-us/sql/t-sql/queries/top-transact-sql
    public override bool LimitsRows(
        string sql
    ) => sql.Contains("TOP(", StringComparison.OrdinalIgnoreCase)
        || sql.Contains("FETCH NEXT", StringComparison.OrdinalIgnoreCase);

    public override string QuoteIdentifier(
        string name
    ) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

    // WHY: This engine has no trigger that runs before the statement; raising the error afterwards rolls the
    // statement back.
    public override Task RejectUpdatesAsync(
        string table,
        string column,
        string message,
        CancellationToken cancellationToken
    ) => ExecuteAsync(
        $"""
        CREATE TRIGGER {QuoteIdentifier($"Reject_{table}_{column}")} ON {QuoteIdentifier(table)} AFTER UPDATE AS
        BEGIN
            SET NOCOUNT ON;
            IF UPDATE({QuoteIdentifier(column)})
            BEGIN
                THROW 50000, N'{message.Replace("'", "''", StringComparison.Ordinal)}', 1;
            END
        END
        """,
        cancellationToken);

    public override async Task<IReadOnlyList<string>> ListTablesAsync(
        CancellationToken cancellationToken
    ) => (await ReadAsync(
            "SELECT CAST(name AS nvarchar(128)) FROM sys.tables WHERE schema_id = SCHEMA_ID()",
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
            SELECT CAST(c.name AS nvarchar(128)), CAST(r.name AS nvarchar(128)), CAST(f.name AS nvarchar(128))
            FROM sys.foreign_key_columns AS k
            JOIN sys.tables AS t ON t.object_id = k.parent_object_id
            JOIN sys.columns AS c ON c.object_id = k.parent_object_id AND c.column_id = k.parent_column_id
            JOIN sys.tables AS r ON r.object_id = k.referenced_object_id
            JOIN sys.columns AS f ON f.object_id = k.referenced_object_id AND f.column_id = k.referenced_column_id
            WHERE t.name = @table AND t.schema_id = SCHEMA_ID()
            """,
            table,
            cancellationToken))
        .Select(row => (row[0], row[1], row[2]))
        .ToArray();

    // WHY: The test that created the database may already be canceled; the database is removed regardless.
    public override async ValueTask DisposeAsync() => await _server.DropAsync(_name, CancellationToken.None);
}

public sealed class SqlServerRelationalKeyTests : RelationalKeySpecification<SqlServerServer>
{
    public SqlServerRelationalKeyTests(
        SqlServerServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class SqlServerScimAdapterTests : ScimAdapterSpecification<SqlServerServer>
{
    public SqlServerScimAdapterTests(
        SqlServerServer server
    ) : base(server) { }

    [Fact]
    public void UseScimSqlServer_TypedHostBuilder_ReturnsTheHostBuilderWithThePrefixedModel()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<ScimAdapterContext>();

        // Act
        var configured = builder.UseScimSqlServer("Server=localhost", "Org_");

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

public sealed class SqlServerScimFdoDeliveryTests : ScimFdoDeliverySpecification<SqlServerServer>
{
    public SqlServerScimFdoDeliveryTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimManufacturerTests : ScimManufacturerSpecification<SqlServerServer>
{
    public SqlServerScimManufacturerTests(
        SqlServerServer server
    ) : base(server) { }
}
