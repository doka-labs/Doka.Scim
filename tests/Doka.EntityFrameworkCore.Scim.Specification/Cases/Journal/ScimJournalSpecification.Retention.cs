namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_OneTickBeforeTheRetentionEnds_RemovesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.BeforeBoundary);

        // Act
        var removed = await run.Journal.PurgeDueAsync(1, TestCancellationToken);

        // Assert
        Assert.Equal(0, removed);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetRetentionAsync_AtTheRetentionBoundary_ReportsTheEntryAsExpired(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.AtBoundary);

        // Act
        var retention = await run.Journal.GetRetentionAsync(
            ScimJournalValues.RetentionRun.Other,
            TestCancellationToken);

        // Assert
        Assert.Equal(1, retention.ExpiredEntries);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetRetentionAsync_LongerPolicyAtTheBoundary_LeavesNoExpiredEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.AtBoundary);

        // Act
        await run.Journal.SetRetentionAsync(
            ScimJournalValues.RetentionRun.Other,
            TimeSpan.FromDays(100),
            TestCancellationToken);

        // Assert
        Assert.Equal(
            0,
            (await run.Journal.GetRetentionAsync(ScimJournalValues.RetentionRun.Other, TestCancellationToken))
            .ExpiredEntries);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_AfterTheOtherInventoryExtendedItsPolicy_RemovesOnlyTheExpiredEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.OtherExtended);

        // Act
        var removed = await run.Journal.PurgeDueAsync(1, TestCancellationToken);

        // Assert
        Assert.Equal(1, removed);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_ReopenedContextAfterThePurge_RemovesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.Reopened);

        // Act
        var removed = await run.Journal.PurgeDueAsync(1, TestCancellationToken);

        // Assert
        Assert.Equal(0, removed);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetRetentionAsync_ReopenedContext_ReportsTheExpiredRemoval(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.ReopenedPurged);

        // Act
        var retention = await run.Journal.GetRetentionAsync(ScimJournalValues.AuditScope, TestCancellationToken);

        // Assert
        Assert.Equal(1, retention.ExpiredRemoved);
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAsync_RemainingEntryOfTheOtherInventory_ErasesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.OtherShortened);

        // Act
        var erased = await run.EraseRemainingAsync();

        // Assert
        Assert.Equal(1, erased);
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAsync_RemainingEntryOfTheOtherInventory_KeepsTheUsersAndTheirReservations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.OtherShortened);

        // Act
        await run.EraseRemainingAsync();

        // Assert
        Assert.Equal(
            2,
            await run
                .Context
                .Set<ScimUser>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            2,
            await run
                .Context
                .Set<ScimIdentityReservation>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAsync_Repeated_ErasesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.Erased);

        // Act
        var erased = await run.EraseRemainingAsync();

        // Assert
        Assert.Equal(0, erased);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_AfterThePrivacyErasure_RemovesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.ErasedTwice);

        // Act
        var removed = await run.Journal.PurgeDueAsync(1, TestCancellationToken);

        // Assert
        Assert.Equal(0, removed);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetRetentionAsync_AfterThePrivacyErasure_ReportsItsCountAndTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.PurgedAfterErasure);

        // Act
        var evidence = await run.Journal.GetRetentionAsync(ScimJournalValues.RetentionRun.Other, TestCancellationToken);

        // Assert
        Assert.Equal(1, evidence.PrivacyRemoved);
        Assert.Equal(run.Clock.GetUtcNow(), evidence.LastRemoval);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_PolicyExtendedBeforeTheDeleteTransaction_KeepsTheStaleCandidate(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var stale = await StaleCleanup.ArrangeAsync(rig);

        // Act
        var removed = await stale.Maintenance.PurgeDueAsync(10, TestCancellationToken);

        // Assert
        Assert.Equal(0, removed);
        Assert.True(stale.Interleave.Fired);
        Assert.Equal(
            1,
            await stale
                .Worker
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_PolicyExtendedBeforeTheDeleteTransaction_LeavesTheExtendedPolicyWithoutRemoval(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var stale = await StaleCleanup.ArrangeAsync(rig);

        // Act
        await stale.Maintenance.PurgeDueAsync(10, TestCancellationToken);

        // Assert
        var applied = await stale.Maintenance.GetRetentionAsync(ScimJournalValues.AuditScope, TestCancellationToken);
        Assert.Equal((TimeSpan.FromDays(120), 0L), (applied.Retention, applied.ExpiredRemoved));
    }

    private enum RetentionStage
    {
        Created,
        BeforeBoundary,
        BoundaryChecked,
        AtBoundary,
        OtherExtended,
        MainPurged,
        Reopened,
        ReopenedPurged,
        OtherShortened,
        Erased,
        ErasedTwice,
        PurgedAfterErasure,
    }

    /// <summary>
    /// Two users with the same name in two inventories under the default retention of 90 days; the stages walk the
    /// clock to the boundary, change the policy of the other inventory, purge, reopen the context and erase.
    /// </summary>
    private sealed class RetentionRun : IAsyncDisposable
    {
        private readonly AuditPolicy _policy = new();
        private readonly JournalRig _rig;
        private string? _remainingId;
        private DbContext? _reopened;
        private RetentionStage _stage = RetentionStage.Created;

        private RetentionRun(
            JournalRig rig
        )
        {
            _rig = rig;
            Journal = rig.Journal(rig.Store(), _policy);
        }

        internal Clock Clock => _rig.Clock;

        internal EfScimJournal<DbContext> Journal { get; private set; }

        internal DbContext Context => _reopened ?? _rig.Db;

        public async ValueTask DisposeAsync()
        {
            if (_reopened is not null)
            {
                await _reopened.DisposeAsync();
            }

            await _rig.DisposeAsync();
        }

        internal static async Task<RetentionRun> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var rig = await JournalRig.StartAsync(server, databaseLevel, efLevel);
            var run = new RetentionRun(rig);
            var store = rig.Store();
            await store.CreateUserAsync(
                ScimJournalValues.AuditScope,
                new ScimUserCreate("shared-name"),
                TestCancellationToken);

            await store.CreateUserAsync(
                ScimJournalValues.RetentionRun.Other,
                new ScimUserCreate("shared-name"),
                TestCancellationToken);

            return run;
        }

        /// <summary>Moves the journal through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            RetentionStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        /// <summary>
        /// Erases one entry of the history of the user whose entry was the only one left, in the other inventory.
        /// </summary>
        internal async Task<int> EraseRemainingAsync()
        {
            // WHY: The first erasure removes that entry, so a repeated erasure names the user found before it.
            _remainingId ??= (await Context
                .Set<ScimJournalEntry>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).ResourceId;

            return await Journal.EraseAsync(
                ScimJournalValues.RetentionRun.Other,
                "User",
                _remainingId,
                1,
                TestCancellationToken);
        }

        // WHY: The clock, the policies and the purges build on each other; every stage starts from the state the
        // stage before it left, as the journal of a running host would.
        private async Task EnterAsync(
            RetentionStage stage
        )
        {
            switch (stage)
            {
                case RetentionStage.BeforeBoundary:
                    Clock.Advance(TimeSpan.FromDays(90) - TimeSpan.FromTicks(1));
                    break;
                case RetentionStage.BoundaryChecked:
                case RetentionStage.MainPurged:
                case RetentionStage.ReopenedPurged:
                case RetentionStage.PurgedAfterErasure:
                    await Journal.PurgeDueAsync(1, TestCancellationToken);
                    break;
                case RetentionStage.AtBoundary:
                    Clock.Advance(TimeSpan.FromTicks(1));
                    break;
                case RetentionStage.OtherExtended:
                    await Journal.SetRetentionAsync(
                        ScimJournalValues.RetentionRun.Other,
                        TimeSpan.FromDays(100),
                        TestCancellationToken);

                    break;
                case RetentionStage.Reopened:
                    _reopened = new DbContext(_rig.Options);
                    var source = new EfScimStore<DbContext>(_reopened, new ScimUserNamePreparation(), Clock, []);
                    Journal = new EfScimJournal<DbContext>(_reopened, source, _policy, Clock);
                    break;
                case RetentionStage.OtherShortened:
                    await Journal.SetRetentionAsync(
                        ScimJournalValues.RetentionRun.Other,
                        TimeSpan.FromDays(30),
                        TestCancellationToken);

                    break;
                case RetentionStage.Erased:
                case RetentionStage.ErasedTwice:
                    await EraseRemainingAsync();
                    break;
                case RetentionStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }

    /// <summary>
    /// An entry that expired a day ago; a worker on its own connection purges it, while a host extends the policy
    /// right before the delete transaction of the worker begins.
    /// </summary>
    private sealed class StaleCleanup
    {
        private StaleCleanup(
            BeforeBegin interleave,
            DbContext worker,
            EfScimJournal<DbContext> maintenance
        )
        {
            Interleave = interleave;
            Worker = worker;
            Maintenance = maintenance;
        }

        internal BeforeBegin Interleave { get; }

        internal DbContext Worker { get; }

        internal EfScimJournal<DbContext> Maintenance { get; }

        internal static async Task<StaleCleanup> ArrangeAsync(
            JournalRig rig
        )
        {
            var policy = new AuditPolicy();
            var source = rig.Store();
            await source.CreateUserAsync(
                ScimJournalValues.AuditScope,
                new ScimUserCreate("stale-worker"),
                TestCancellationToken);

            rig.Clock.Advance(TimeSpan.FromDays(91));
            var authorized = rig.Journal(source, policy);
            var interleave = new BeforeBegin(cancellationToken => authorized.SetRetentionAsync(
                ScimJournalValues.AuditScope,
                TimeSpan.FromDays(120),
                cancellationToken));

            var worker = new DbContext(
                HostBuilder<DbContext>(rig.Database)
                    .UseScimStore()
                    .AddInterceptors(interleave)
                    .Options);

            rig.Disposables.Add(worker);
            var maintenance = new EfScimJournal<DbContext>(
                worker,
                new EfScimStore<DbContext>(worker, new ScimUserNamePreparation(), rig.Clock, []),
                policy,
                rig.Clock);

            return new StaleCleanup(interleave, worker, maintenance);
        }
    }
}
