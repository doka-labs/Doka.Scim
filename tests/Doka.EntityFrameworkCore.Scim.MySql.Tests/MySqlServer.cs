using Doka.EntityFrameworkCore.Scim.MySql.Tests;
using Doka.Scim.Accounts;
using Doka.Scim.TestInfrastructure;
using DotNet.Testcontainers.Containers;
using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

[assembly: AssemblyFixture(typeof(MySqlServer))]

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// One MySQL or MariaDB container for the test assembly; every test case gets its own database. The target is a
/// service of the compose file, MariaDB 12.3 by default, changed with DOKA_SCIM_MYSQL_TARGET.
/// </summary>
public sealed class MySqlServer : IScimConcurrentWriteServer, IAsyncLifetime
{
    private const string DefaultTarget = "mariadb123";
    private const int Port = 3306;

    private readonly string _password = DatabaseContainer.NewPassword();
    private IContainer? _container;
    private string? _image;

    /// <summary>Gets the test target of this run.</summary>
    internal static string Target { get; } = DatabaseImages.TargetFrom("DOKA_SCIM_MYSQL_TARGET", DefaultTarget);

    /// <summary>Gets whether the target is a MariaDB line.</summary>
    internal static bool IsMariaDb => Target.StartsWith("mariadb", StringComparison.Ordinal);

    /// <summary>Gets the tag of the server image, which is the server version.</summary>
    internal string Tag => DatabaseImages.TagOf(Assert.IsType<string>(_image, exactMatch: false));

    /// <summary>
    /// Gets the text the answer of the server to <c>SELECT VERSION()</c> starts with: MariaDB appends its name to
    /// the version, MySQL reports the version alone.
    /// </summary>
    internal string ReportedVersion => IsMariaDb
        ? Tag + "-MariaDB"
        : Tag;

    /// <summary>Gets the server version Entity Framework generates SQL for.</summary>
    internal MySqlServerVersion Version => IsMariaDb
        ? MySqlServerVersion.MariaDb(System.Version.Parse(Tag))
        : MySqlServerVersion.MySql(System.Version.Parse(Tag));

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        _image = DatabaseImages.Get(Target);

        // WHY: The account sample reads its MariaDB line from this variable. The cases that drive the sample in
        // this process read it there, and the sample processes they start inherit it.
        if (IsMariaDb)
        {
            Environment.SetEnvironmentVariable(DemoServer.Setting, Tag);
        }

        // WHY: Every test case pools connections to its own database on the one server; the default limit of 151
        // connections is sized for one application, not for a test assembly that runs its classes in parallel.
        const string connectionLimit = "--max-connections=2000";

        // WHY: The servers of the compose file run with this character set and collation, and the tests run on
        // the same defaults. The SCIM tables do not depend on them: the adapter declares utf8mb4 itself, and the
        // cases that create a latin1 database prove that.
        const string characterSet = "--character-set-server=utf8mb4";
        const string collation = "--collation-server=utf8mb4_unicode_ci";
        _container = IsMariaDb
            ? DatabaseContainer
                .BindToLoopback(
                    new MariaDbBuilder(_image)
                        .WithUsername("root")
                        .WithPassword(_password)
                        .WithCommand(connectionLimit, characterSet, collation))
                .Build()
            : DatabaseContainer
                .BindToLoopback(
                    new MySqlBuilder(_image)
                        .WithUsername("root")
                        .WithPassword(_password)
                        .WithEnvironment("MYSQL_ROOT_HOST", "%")
                        .WithCommand(connectionLimit, characterSet, collation))
                .Build();

        await _container.StartAsync(cancellationToken);
        await DatabaseContainer.WaitUntilReadyAsync(
            () => new MySqlConnection(Connection(string.Empty, pooled: false)),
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
        var database = new MySqlDatabase(
            this,
            "scim",
            pooled: false,
            requiredLine: null,
            characterSet: null,
            MySqlDatabasePool.Take(MySqlDatabasePool.Key));

        await database.StartAsync(cancellationToken);

        return database;
    }

    public async Task<ScimTestDatabase> CreateFreshAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = new MySqlDatabase(this, "scim", pooled: false, requiredLine: null, characterSet: null);
        await database.StartAsync(cancellationToken);

        return database;
    }

    /// <summary>Returns the database of a case that runs on every target of the provider.</summary>
    internal MySqlDatabase CreateDatabase(
        string name
    ) => new(this, name, pooled: true, requiredLine: null, characterSet: null);

    /// <summary>
    /// Returns a database whose default character set is latin1, as on a server that still runs with that
    /// default. The database declares it itself, so the case does not depend on the settings of the server.
    /// </summary>
    internal MySqlDatabase CreateLatin1Database(
        string name
    ) => new(this, name, pooled: true, requiredLine: null, "latin1");

    /// <summary>
    /// Returns the database of a case that runs on every MariaDB line and is skipped on MySQL, because its subject
    /// is defined for MariaDB only.
    /// </summary>
    internal MySqlDatabase CreateMariaDbDatabase(
        string name
    ) => new(this, name, pooled: true, "mariadb", characterSet: null);

    /// <summary>
    /// Returns the database of a case that drives the account sample through its own entry points. The sample
    /// reads the MariaDB line of this run from its setting, which this fixture sets when it starts. The sample
    /// targets MariaDB only, so such a case is skipped on MySQL.
    /// </summary>
    internal MySqlDatabase CreateSampleDatabase(
        string name
    ) => new(this, name, pooled: true, "mariadb", characterSet: null);

    internal async Task ExecuteAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new MySqlConnection(Connection(string.Empty, pooled: false));
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal string Connection(
        string database,
        bool pooled
    )
    {
        var builder = new MySqlConnectionStringBuilder
        {
            Server = Assert.IsType<IContainer>(_container, exactMatch: false)
                .Hostname,
            Port = _container.GetMappedPublicPort(Port),
            Database = database,
            UserID = "root",
            Password = _password,

            // WHY: The speed of the machine must not decide a case; zero waits without a limit.
            ConnectionTimeout = 0,
            DefaultCommandTimeout = 0,
        };

        if (!pooled)
        {
            builder.Pooling = false;
            builder.AllowPublicKeyRetrieval = true;
            builder.SslMode = MySqlSslMode.None;
        }

        return builder.ConnectionString;
    }
}

/// <summary>The MySQL or MariaDB database of one test case.</summary>
internal sealed class MySqlDatabase : ScimTestDatabase
{
    private readonly string? _characterSet;
    private readonly MySqlDatabaseLease? _lease;
    private readonly string _name;
    private readonly string _poolKey = MySqlDatabasePool.Key;
    private readonly bool _pooled;
    private readonly string? _requiredLine;
    private readonly PooledSchema? _reuse;
    private readonly MySqlServer _server;
    private bool _created;

    public MySqlDatabase(
        MySqlServer server,
        string name,
        bool pooled,
        string? requiredLine,
        string? characterSet
    )
    {
        _server = server;
        _name = $"{name}_{Guid.NewGuid():N}";
        _pooled = pooled;
        _requiredLine = requiredLine;
        _characterSet = characterSet;
    }

    /// <summary>Creates a database of the pool: an idle one of the test class when one exists.</summary>
    public MySqlDatabase(
        MySqlServer server,
        string name,
        bool pooled,
        string? requiredLine,
        string? characterSet,
        PooledSchema? reuse
    ) : this(server, name, pooled, requiredLine, characterSet)
    {
        _reuse = reuse;
        _name = reuse?.Name ?? _name;
        _created = reuse is not null;
        _lease = new MySqlDatabaseLease(_name, _server.Connection(string.Empty, pooled: true), reuse);
    }

    public override string Engine => MySqlServer.IsMariaDb
        ? "mariadb"
        : "mysql";

    // WHY: A pooled database outlives its case and its cases run fast; pooled connections keep the client from
    // exhausting its ephemeral ports, and the driver resets the session state when it reuses a connection.
    public override string ConnectionString => _server.Connection(_name, _pooled || _lease is not null);

    public override string Tag => _server.Tag;

    public override string ProviderName => "Doka.EntityFrameworkCore.MySql";

    /// <summary>
    /// Creates the empty database; a case that does not run on the target of this run is skipped here.
    /// </summary>
    public async Task StartAsync(
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(
            _requiredLine is null || MySqlServer.Target.StartsWith(_requiredLine, StringComparison.Ordinal),
            $"This case runs on the {_requiredLine} target only; the target of this run is {MySqlServer.Target}.");

        if (!_created)
        {
            var defaults = _characterSet is null
                ? string.Empty
                : " CHARACTER SET " + _characterSet;

            await _server.ExecuteAsync($"CREATE DATABASE `{_name}`{defaults}", cancellationToken);
            _created = true;
        }

        if (_lease is not null)
        {
            if (_reuse is null)
            {
                await using var connection = new MySqlConnection(_lease.AdminConnection);
                await connection.OpenAsync(cancellationToken);
                _lease.Fingerprint = await MySqlDatabasePool.FingerprintAsync(connection, _name);
            }

            MySqlDatabasePool.Open(_lease);
        }
    }

    /// <summary>Routes the schema creation of a pooled database through the pooled creator.</summary>
    private DbContextOptionsBuilder Pooled(
        DbContextOptionsBuilder builder
    )
    {
        if (_lease is not null)
        {
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
                PooledMySqlCreatorExtension.Instance);
        }

        return builder;
    }

    public string GetConnectionString() => ConnectionString;

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder
    ) => Pooled(builder.UseMySql(ConnectionString, _server.Version, options => options.UseScim()));

    public override DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder,
        DbConnection connection
    ) => Pooled(builder.UseMySql(connection, _server.Version, options => options.UseScim()));

    public override DbContextOptionsBuilder UseScim(
        DbContextOptionsBuilder builder,
        string tablePrefix = ""
    ) => Pooled(builder.UseScimMySql(ConnectionString, tablePrefix, _server.Version));

    public override DbConnection CreateScimConnection() => new MySqlConnection(
        new MySqlConnectionStringBuilder(ConnectionString) { GuidFormat = MySqlGuidFormat.Binary16 }.ConnectionString);

    public override DbContextOptionsBuilder UseScimConnection(
        DbContextOptionsBuilder builder,
        DbConnection connection,
        string tablePrefix = ""
    ) => Pooled(builder.UseScimMySqlConnection(connection, tablePrefix, _server.Version));

    public override bool IsForeignKeyViolation(
        Exception exception
    ) => exception is MySqlException { Number: 1452 };

    public override bool LimitsRows(
        string sql
    ) => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase);

    public override string QuoteIdentifier(
        string name
    ) => "`" + name.Replace("`", "``", StringComparison.Ordinal) + "`";

    // WHY: A trigger of this engine belongs to the whole row, so it compares the column itself.
    public override Task RejectUpdatesAsync(
        string table,
        string column,
        string message,
        CancellationToken cancellationToken
    ) => ExecuteAsync(
        $"""
        CREATE TRIGGER {QuoteIdentifier($"Reject_{table}_{column}")}
        BEFORE UPDATE ON {QuoteIdentifier(table)} FOR EACH ROW
        BEGIN
            IF NOT (NEW.{QuoteIdentifier(column)} <=> OLD.{QuoteIdentifier(column)}) THEN
                SIGNAL SQLSTATE '45000'
                    SET MESSAGE_TEXT = '{message.Replace("'", "''", StringComparison.Ordinal)}';
            END IF;
        END
        """,
        cancellationToken);

    public override async Task<IReadOnlyList<string>> ListTablesAsync(
        CancellationToken cancellationToken
    ) => (await ReadAsync(
            """
            SELECT TABLE_NAME FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE'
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
            SELECT COLUMN_NAME, REFERENCED_TABLE_NAME, REFERENCED_COLUMN_NAME
            FROM information_schema.KEY_COLUMN_USAGE
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND REFERENCED_TABLE_NAME IS NOT NULL
            """,
            table,
            cancellationToken))
        .Select(row => (row[0], row[1], row[2]))
        .ToArray();

    public override bool IsUniqueViolation(
        Exception exception
    ) => exception is MySqlException { Number: 1062 };

    public override bool IsLockFailure(
        Exception exception
    ) => exception is MySqlException { Number: 1213 or 1205 };

    /// <summary>Reads the version the server of this database reports.</summary>
    internal async Task<string> ReadVersionAsync(
        CancellationToken cancellationToken
    ) => (await ReadAsync("SELECT VERSION()", table: null, cancellationToken))
        .Single()[0];

    public override async ValueTask DisposeAsync()
    {
        if (!_created)
        {
            return;
        }

        if (_lease is not null
            && await TryKeepAsync(_lease))
        {
            return;
        }

        if (_pooled || _lease is not null)
        {
            await using var connection = new MySqlConnection(ConnectionString);
            await MySqlConnection.ClearPoolAsync(connection);
        }

        // WHY: The test that created the database may already be canceled; the database is removed regardless.
        await _server.ExecuteAsync($"DROP DATABASE IF EXISTS `{_name}`", CancellationToken.None);
    }

    // WHY: A database the pool cannot inspect or clean is removed like any other, so a driver failure here means
    // only that the database is not kept.
    private async Task<bool> TryKeepAsync(
        MySqlDatabaseLease lease
    )
    {
        try
        {
            await MySqlDatabasePool.EndSessionsAsync(lease);
            await using (var connection = new MySqlConnection(ConnectionString))
            {
                await MySqlConnection.ClearPoolAsync(connection);
            }

            return await MySqlDatabasePool.CloseAsync(lease, _poolKey);
        }
        catch (MySqlException)
        {
            return false;
        }
    }
}

public sealed class MySqlRelationalKeyTests : RelationalKeySpecification<MySqlServer>
{
    public MySqlRelationalKeyTests(
        MySqlServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class MySqlScimAdapterTests : ScimAdapterSpecification<MySqlServer>
{
    public MySqlScimAdapterTests(
        MySqlServer server
    ) : base(server) { }

    [Theory]
    [InlineData("mariadb")]
    [InlineData("mysql")]
    public void UseScimMySql_TypedHostBuilder_ConfiguresTheOriginalBuilderWithThePrefix(
        string engine
    )
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<ScimAdapterContext>();

        // Act
        var configured = engine switch
        {
            "mariadb" => builder.UseScimMySql("Server=localhost", "Org_"),
            "mysql" => builder.UseScimMySql("Server=localhost", "Org_", MySqlServerVersion.MySql(new Version(8, 4))),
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
}

public sealed class MySqlScimFdoDeliveryTests : ScimFdoDeliverySpecification<MySqlServer>
{
    public MySqlScimFdoDeliveryTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimManufacturerTests : ScimManufacturerSpecification<MySqlServer>
{
    public MySqlScimManufacturerTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimMembershipPrefixTests : ScimMembershipPrefixSpecification<MySqlServer>
{
    public MySqlScimMembershipPrefixTests(
        MySqlServer server
    ) : base(server) { }
}
