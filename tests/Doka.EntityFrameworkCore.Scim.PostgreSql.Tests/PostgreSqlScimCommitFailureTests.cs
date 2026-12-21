namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

/// <summary>
/// A deferred constraint trigger fails the first COMMIT of a create with a chosen SQLSTATE. Its counter is a sequence,
/// so the rollback of the failed commit does not reset it, and it shows how often the unit reached its commit.
/// </summary>
public sealed class PostgreSqlScimCommitFailureTests
{
    private const string Prefix = "MyApp_";

    private readonly PostgreSqlServer _server;

    public PostgreSqlScimCommitFailureTests(
        PostgreSqlServer server
    )
    {
        _server = server;
    }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("40001")]
    [InlineData("40P01")]
    public async Task CreateUserAsync_ConflictAtTheFirstCommit_StoresTheUserOnce(
        string sqlState
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(_server, sqlState);

        // Act
        await rig.CreateAsync("alice");

        // Assert
        Assert.Equal((1, 1), await rig.StoredAsync());
    }

    [Theory]
    [InlineData("40001")]
    [InlineData("40P01")]
    public async Task CreateUserAsync_ConflictAtTheFirstCommit_CommitsOnTheSecondAttempt(
        string sqlState
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(_server, sqlState);

        // Act
        await rig.CreateAsync("alice");

        // Assert
        Assert.Equal(2, await rig.CommitsAsync());
    }

    [Fact]
    public async Task CreateUserAsync_OtherFailureAtTheCommit_RunsNoSecondAttempt()
    {
        // Arrange
        await using var rig = await Rig.StartAsync(_server, "23514");

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync("alice"));

        // Assert
        Assert.Equal(
            "23514",
            Assert.IsType<PostgresException>(error)
                .SqlState);

        Assert.Equal(1, await rig.CommitsAsync());
    }

    [Fact]
    public async Task CreateUserAsync_AfterAnotherFailureAtTheCommit_RequiresANewContext()
    {
        // Arrange
        await using var rig = await Rig.StartAsync(_server, "23514");
        _ = await Record.ExceptionAsync(() => rig.CreateAsync("alice"));

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync("bob"));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    private sealed class CommitContext : DbContext
    {
        public CommitContext(
            DbContextOptions<CommitContext> options
        ) : base(options) { }
    }

    /// <summary>A store on its own database and connection whose first commit of a user fails.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly CommitContext _db;

        private Rig(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            var builder = new DbContextOptionsBuilder<CommitContext>();
            database.UseHost(builder, connection);
            _db = new CommitContext(
                builder.UseScimStore(Prefix)
                    .Options);
        }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<Rig> StartAsync(
            PostgreSqlServer server,
            string sqlState
        )
        {
            var database = await server.CreateAsync(0, 0, TestCancellationToken);
            var connection = database.CreateScimConnection();
            var rig = new Rig(database, connection);
            await rig._db.Database.EnsureCreatedAsync(TestCancellationToken);
            await rig.ArmAsync(sqlState);

            return rig;
        }

        internal Task<ScimStoredResource> CreateAsync(
            string userName
        ) => new EfScimStore<CommitContext>(_db, new ScimUserNamePreparation(), TimeProvider.System, [])
            .CreateUserAsync(
                new ScimProvisioningScope("tenant", "source", "actor"),
                new ScimUserCreate(userName),
                TestCancellationToken);

        internal async Task<(int Resources, int Reservations)> StoredAsync()
        {
            await using var connection = _database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);

            return (await CountAsync(connection, Prefix + "ScimResources"),
                await CountAsync(connection, Prefix + "ScimIdentityReservations"));
        }

        internal async Task<int> CommitsAsync()
        {
            await using var connection = _database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT last_value FROM commit_fault_calls";

            return Convert.ToInt32(
                await command.ExecuteScalarAsync(TestCancellationToken),
                CultureInfo.InvariantCulture);
        }

        private static async Task<int> CountAsync(
            DbConnection connection,
            string table
        )
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT count(*) FROM \"{table}\"";

            return Convert.ToInt32(
                await command.ExecuteScalarAsync(TestCancellationToken),
                CultureInfo.InvariantCulture);
        }

        private async Task ArmAsync(
            string sqlState
        )
        {
            // WHY: A deferred constraint trigger runs inside COMMIT, so its error is the commit's own failure and
            // PostgreSQL rolls the transaction back.
            var sql = $"""
                CREATE SEQUENCE commit_fault_calls;
                CREATE FUNCTION commit_fault() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF nextval('commit_fault_calls') = 1 THEN
                        RAISE EXCEPTION 'injected commit failure' USING ERRCODE = '{sqlState}';
                    END IF;
                    RETURN NULL;
                END $$;
                CREATE CONSTRAINT TRIGGER commit_fault AFTER INSERT ON "{Prefix}ScimResources"
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION commit_fault();
                """;

            await _db.Database.ExecuteSqlRawAsync(sql, TestCancellationToken);
        }
    }
}
