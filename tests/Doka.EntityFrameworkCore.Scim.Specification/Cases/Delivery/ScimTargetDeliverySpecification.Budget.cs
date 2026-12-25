namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The processing time of an operation ends inside a store unit that also stages a delivery.</summary>
public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    private const string TimeExhausted = "The configured SCIM operation time was exhausted.";

    [Theory]
    [DatabaseLines(ScimBudgetEndPoint.Command, 1)]
    [DatabaseLines(ScimBudgetEndPoint.CommandReportedAsFailure, 1)]
    [DatabaseLines(ScimBudgetEndPoint.RepeatedCommand, 2)]
    public async Task CreateUserAsync_TimeEndsAtACommand_Returns503AndStoresNothing(
        int databaseLevel,
        int efLevel,
        ScimBudgetEndPoint point,
        int commands
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var rig = new BudgetRig(database, point, IsJournalInsert);
        rig.End.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync(TestCancellationToken));

        // Assert
        AssertTimeExhausted(error);
        Assert.Equal(commands, rig.End.Commands);
        var rows = await rig.CountAsync(TestCancellationToken);
        Assert.Equal([0, 0, 0], rows);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_TimeEndsAtTheCommit_ReturnsTheStoredUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var rig = new BudgetRig(database, ScimBudgetEndPoint.Commit, IsJournalInsert);
        rig.End.Armed = true;

        // Act
        var created = await rig.CreateAsync(TestCancellationToken);

        // Assert
        Assert.NotEmpty(created.Id);
        var rows = await rig.CountAsync(TestCancellationToken);
        Assert.Equal([1, 1, 1], rows);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_TimeEndsWithAnUnconfirmedCommit_KeepsTheDatabaseFailure(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var rig = new BudgetRig(database, ScimBudgetEndPoint.UnconfirmedCommit, IsJournalInsert);
        rig.End.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync(TestCancellationToken));

        // Assert
        // WHY: The user is stored, so an answer that only names the time limit would claim a refused write.
        Assert.IsType<ScimCanceledCommand>(error);
        var rows = await rig.CountAsync(TestCancellationToken);
        Assert.Equal([1, 1, 1], rows);
    }

    [Theory]
    [DatabaseLines(ScimBudgetEndPoint.Command)]
    [DatabaseLines(ScimBudgetEndPoint.CommandReportedAsFailure)]
    public async Task GetUserAsync_TimeEndsAtACommand_Returns503(
        int databaseLevel,
        int efLevel,
        ScimBudgetEndPoint point
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var rig = new BudgetRig(database, point, _ => true);
        var created = await rig.CreateAsync(TestCancellationToken);
        rig.End.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => rig.ReadAsync(created.Id, TestCancellationToken));

        // Assert
        AssertTimeExhausted(error);
        Assert.Equal(1, rig.End.Commands);
    }

    [Theory]
    [DatabaseLines(ScimBudgetEndPoint.Command)]
    [DatabaseLines(ScimBudgetEndPoint.CommandReportedAsFailure)]
    public async Task DeleteAsync_TimeEndsAtACommand_Returns503AndKeepsTheUser(
        int databaseLevel,
        int efLevel,
        ScimBudgetEndPoint point
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var rig = new BudgetRig(database, point, IsJournalInsert);
        var user = await rig.CreateAsync(TestCancellationToken);
        rig.End.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => rig.DeleteAsync(user.Id, TestCancellationToken));

        // Assert
        AssertTimeExhausted(error);
        Assert.Equal(1, rig.End.Commands);
        var rows = await rig.CountAsync(TestCancellationToken);
        Assert.Equal([1, 1, 1], rows);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_TimeEndsWhileItWaitsOnARowLock_Returns503AndKeepsTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        Assert.SkipWhen(database.Engine == "sqlite", "SQLite has one writer and no row locks to wait on.");
        await using var rig = new BudgetRig(database, ScimBudgetEndPoint.Commit, _ => false);
        var created = await rig.CreateAsync(TestCancellationToken);
        await using var holder = rig.Open();
        await using var lockOwner = await holder.Database.BeginTransactionAsync(TestCancellationToken);
        await holder
            .Set<ScimResourceRecord>()
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.IdBucket, row => row.IdBucket),
                TestCancellationToken);

        // Act
        var deletion = DeletionErrorAsync(rig, created.Id);

        await using var observer = rig.Open();
        await ScimLockWait.BlockedOrDoneAsync(observer, deletion, TestCancellationToken);
        rig.BudgetClock.End();
        var error = await deletion;

        // Assert
        AssertTimeExhausted(error);
        await lockOwner.RollbackAsync(TestCancellationToken);
        var rows = await rig.CountAsync(TestCancellationToken);
        Assert.Equal([1, 1, 1], rows);
    }

    private static void AssertTimeExhausted(
        Exception? error
    )
    {
        var refused = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, refused.Status);
        Assert.Equal(TimeExhausted, refused.Message);
    }

    private static Task<Exception?> DeletionErrorAsync(
        BudgetRig rig,
        string id
    ) => Record
        .ExceptionAsync(() => rig.DeleteAsync(id, TestCancellationToken))
        .AsTask();

    // WHY: SaveChanges can batch the journal insert with the inserts of the other rows.
    private static bool IsJournalInsert(
        string command
    ) => command.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("App_ScimJournalEntries", StringComparison.Ordinal);

    /// <summary>
    ///     A store with a delivery profile whose operations run under a budget; the retrying strategy repeats an
    ///     attempt that failed with a transient error.
    /// </summary>
    private sealed class BudgetRig : IAsyncDisposable
    {
        private readonly TestDb _db;
        private readonly Sandbox _sandbox;
        private readonly ServiceProvider _services;
        private readonly EfScimStore<TestDb> _store;

        internal BudgetRig(
            ScimTestDatabase database,
            ScimBudgetEndPoint point,
            Func<string, bool> matches
        )
        {
            _sandbox = new Sandbox(database);
            _services = BudgetClock.Services();
            End = new ScimBudgetEnd(BudgetClock, point, matches);
            var builder = new DbContextOptionsBuilder<TestDb>();
            database.UseHost(builder);
            _db = new TestDb(
                ScimRetryingExecutionStrategy
                    .Use(builder.UseScimStore("App_"))
                    .AddInterceptors(End)
                    .Options);

            _store = _sandbox.Store(_db, CreateProfile());
        }

        internal ScimBudgetClock BudgetClock { get; } = new();

        internal ScimBudgetEnd End { get; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _services.DisposeAsync();
            _sandbox.Dispose();
        }

        /// <summary>Opens a context on its own connection beside the store.</summary>
        internal TestDb Open() => _sandbox.OpenSeparate();

        internal Task<ScimStoredResource> CreateAsync(
            CancellationToken cancellationToken
        ) => ScimOperationBudget.WriteAsync(
            _services,
            token => _store.CreateUserAsync(Scope, new ScimUserCreate("alice", DisplayName: "Alice"), token),
            cancellationToken);

        internal Task<ScimStoredResource?> ReadAsync(
            string id,
            CancellationToken cancellationToken
        ) => ScimOperationBudget.ReadAsync(
            _services,
            token => _store.GetUserAsync(Scope, id, token),
            cancellationToken);

        internal Task<bool> DeleteAsync(
            string id,
            CancellationToken cancellationToken
        ) => ScimOperationBudget.WriteAsync(
            _services,
            async token =>
            {
                await _store.DeleteAsync(Scope, ScimIdentityResourceTypes.User, id, null, token);

                return true;
            },
            cancellationToken);

        /// <summary>Counts the stored resources, journal entries and delivery messages.</summary>
        internal async Task<int[]> CountAsync(
            CancellationToken cancellationToken
        )
        {
            await using var db = Open();

            return
            [
                await db
                    .Set<ScimResourceRecord>()
                    .CountAsync(cancellationToken),
                await db
                    .Set<ScimJournalEntry>()
                    .CountAsync(cancellationToken),
                await db
                    .Set<ScimDeliveryMessage>()
                    .CountAsync(cancellationToken),
            ];
        }
    }
}
