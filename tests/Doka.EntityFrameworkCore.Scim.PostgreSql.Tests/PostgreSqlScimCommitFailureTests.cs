namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

/// <summary>
/// A deferred constraint trigger fails the first COMMIT of a write to the resources with a chosen SQLSTATE. Its counter
/// is a sequence, so the rollback of the failed commit does not reset it, and it shows how often the unit reached its
/// commit.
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

    [Theory]
    [InlineData("40001")]
    [InlineData("40P01")]
    public async Task RunReplayableMutationAsync_ConflictAtTheFirstCommit_StoresTheChangeOnce(
        string sqlState
    )
    {
        // Arrange
        await using var rig = await Rig.StartWithUserAsync(_server, sqlState);
        var before = await rig.RevisionAsync();

        // Act
        await rig.Store.RunReplayableMutationAsync(Rig.Scope, rig.RaiseRevisionAsync, TestCancellationToken);

        // Assert
        Assert.Equal((before + 1, 2), (await rig.RevisionAsync(), await rig.CommitsAsync()));
    }

    [Theory]
    [InlineData("40001")]
    [InlineData("40P01")]
    public async Task RunMutationAsync_ConflictAtTheCommit_ReportsABusyStoreWithoutTheChange(
        string sqlState
    )
    {
        // Arrange
        await using var rig = await Rig.StartWithUserAsync(_server, sqlState);
        var before = await rig.RevisionAsync();
        var evidence = new ScimTransactionEvidence();

        // Act
        var error = await Record.ExceptionAsync(() => rig.Store.RunMutationAsync(
            Rig.Scope.WithTransactionEvidence(evidence),
            rig.RaiseRevisionAsync,
            null,
            TestCancellationToken));

        // Assert
        var busy = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.Equal((503, "The provisioning inventory is busy."), (busy.Status, busy.Message));
        Assert.Equal(ScimTransactionOutcome.RolledBack, evidence.Outcome);
        Assert.Equal((before, 1), (await rig.RevisionAsync(), await rig.CommitsAsync()));
    }

    [Fact]
    public async Task RunMutationAsync_AfterAConflictAtTheCommit_KeepsTheContextUsable()
    {
        // Arrange
        await using var rig = await Rig.StartWithUserAsync(_server, "40001");
        var before = await rig.RevisionAsync();
        _ = await Record.ExceptionAsync(() => rig.Store.RunMutationAsync(
            Rig.Scope,
            rig.RaiseRevisionAsync,
            null,
            TestCancellationToken));

        // Act
        await rig.Store.RunMutationAsync(Rig.Scope, rig.RaiseRevisionAsync, null, TestCancellationToken);

        // Assert
        Assert.Equal(before + 1, await rig.RevisionAsync());
    }

    private sealed class CommitContext : DbContext
    {
        public CommitContext(
            DbContextOptions<CommitContext> options
        ) : base(options) { }
    }

    /// <summary>A store on its own database and connection whose first commit of a resource fails.</summary>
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

        internal static ScimProvisioningScope Scope => new("tenant", "source", "actor");

        internal EfScimStore<CommitContext> Store => new(_db, new ScimUserNamePreparation(), TimeProvider.System, []);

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
            var rig = await OpenAsync(server);
            await rig.ArmAsync(sqlState);

            return rig;
        }

        /// <summary>Starts with one stored user, so the first write after it meets the failing commit.</summary>
        internal static async Task<Rig> StartWithUserAsync(
            PostgreSqlServer server,
            string sqlState
        )
        {
            var rig = await OpenAsync(server);
            await rig.CreateAsync("alice");
            await rig.ArmAsync(sqlState);

            return rig;
        }

        private static async Task<Rig> OpenAsync(
            PostgreSqlServer server
        )
        {
            var database = await server.CreateAsync(0, 0, TestCancellationToken);
            var connection = database.CreateScimConnection();
            var rig = new Rig(database, connection);
            await rig._db.Database.EnsureCreatedAsync(TestCancellationToken);

            return rig;
        }

        internal Task<ScimStoredResource> CreateAsync(
            string userName
        ) => Store.CreateUserAsync(Scope, new ScimUserCreate(userName), TestCancellationToken);

        /// <summary>Changes the stored user inside a unit of the store.</summary>
        internal Task<int> RaiseRevisionAsync(
            ScimCreateSession session,
            CancellationToken cancellationToken
        ) => _db.Database.ExecuteSqlRawAsync(
            $"UPDATE \"{Prefix}ScimResources\" SET \"Revision\" = \"Revision\" + 1",
            cancellationToken);

        internal async Task<int> RevisionAsync()
        {
            await using var connection = _database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT \"Revision\" FROM \"{Prefix}ScimResources\"";

            return Convert.ToInt32(
                await command.ExecuteScalarAsync(TestCancellationToken),
                CultureInfo.InvariantCulture);
        }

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
                CREATE CONSTRAINT TRIGGER commit_fault AFTER INSERT OR UPDATE ON "{Prefix}ScimResources"
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION commit_fault();
                """;

            await _db.Database.ExecuteSqlRawAsync(sql, TestCancellationToken);
        }
    }
}
