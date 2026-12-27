using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    // WHY: The renewal comes 300 ms into the default wait, so 700 ms are left and the stale bound stays the shorter
    // one.
    private const int Renewal = 300;

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task TryEnterAsync_OlderReadFinishedDuringTheWatch_TakesThePermitAtTheBoundOfTheFirstLook(
        int databaseLevel,
        int efLevel,
        bool queuedBeforeTheRead,
        bool snapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var watch = await LateWatch.StartAsync(database, queuedBeforeTheRead, snapshot, cancellationToken);
        var admission = watch.Admission;

        // Act
        var firstLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watch.Clock.Now += TimeSpan.FromMilliseconds(StaleBound) - TimeSpan.FromTicks(1);
        await watch.FinishReadAsync();
        var beforeTheBound = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watch.Clock.Now += TimeSpan.FromTicks(1);
        await using var taken = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Null(firstLook);
        Assert.Null(beforeTheBound);
        Assert.NotNull(taken);
    }

    [Theory]
    [DatabaseLines]
    public async Task TryEnterAsync_UpdateOfTheWatcherFailedDuringTheWatch_TakesThePermitAtTheBoundOfTheFirstLook(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var stopped = BuildNode(database, clock);
        await QueueOnStoppedNodeAsync(stopped, clock, 0, false, cancellationToken);
        var watcherClock = new ParkingClock();
        var outage = new ScimAdmissionOutage();
        await using var watcher = BuildNode(database, watcherClock, outage);
        var admission = watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        outage.Begin(updatesOnly: true);
        var failed = await Record.ExceptionAsync(async () => await admission.EnterAsync(
            ScimAdmissionUse.Request,
            cancellationToken));

        outage.End();
        watcherClock.Now += TimeSpan.FromMilliseconds(StaleBound) - TimeSpan.FromTicks(1);
        var beforeTheBound = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watcherClock.Now += TimeSpan.FromTicks(1);
        await using var taken = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.NotNull(failed);
        Assert.Null(beforeTheBound);
        Assert.NotNull(taken);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_ReadBeforeTheRenewalOfAWaiter_ShowsTheWaitOfTheNewerObservation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var watch = await LateWatch.StartAsync(database, true, true, cancellationToken);
        await watch.Admission.GetSnapshotAsync(cancellationToken);
        watch.Clock.Now += TimeSpan.FromMilliseconds(100);

        // Act
        var older = await watch.FinishReadAsync();
        var current = await watch.Admission.GetSnapshotAsync(cancellationToken);

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(Renewal + 100), older?.OldestWait);
        Assert.Equal(TimeSpan.FromMilliseconds(Renewal + 100), current.OldestWait);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_ReadBeforeAWaiterLeft_CountsItOnlyInTheOlderState(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Ordered(1, false), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        var gate = new FinishedReadGate();
        await using var peer = BuildNode(database, new ParkingClock(), gate);
        var observer = peer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        gate.HoldNext();
        var reading = observer.GetSnapshotAsync(cancellationToken);
        await gate.Arrived.WaitAsync(cancellationToken);
        await ServeAsync(held, waiting, clock);
        await observer.GetSnapshotAsync(cancellationToken);

        // Act
        gate.Open();
        var older = await reading;
        var current = await observer.GetSnapshotAsync(cancellationToken);

        // Assert
        Assert.Equal((1, TimeSpan.Zero), (older.Waiting, older.OldestWait));
        Assert.Equal((0, null), (current.Waiting, current.OldestWait));
    }

    [Theory]
    [DatabaseLines]
    public async Task TryEnterAsync_DatabaseRestoredToAnEarlierRevision_StillEndsTheWaitOfAStoppedNode(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var stopped = BuildNode(database, clock);
        var leaving = await StartAsync(stopped, Ordered(1, false), cancellationToken);
        var held = await HoldAsync(leaving, 1, cancellationToken);
        var watcherClock = new ParkingClock();
        await using var watcher = BuildNode(database, watcherClock);
        var admission = watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await RequireQueuedAsync(admission, cancellationToken);
        await QueueAsync(leaving, clock, 1, cancellationToken);
        await held[0]
            .DisposeAsync();

        await SetRevisionAsync(stopped, 0, cancellationToken);

        // Act
        var firstLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watcherClock.Now += TimeSpan.FromMilliseconds(StaleBound);
        await using var taken = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Null(firstLook);
        Assert.NotNull(taken);
    }

    private static async Task SetRevisionAsync(
        ServiceProvider node,
        long revision,
        CancellationToken cancellationToken
    )
    {
        await using var scope = node.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<Context>()
            .Set<ScimAdmissionState>()
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, revision), cancellationToken);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_ReadBeforeThePermitWasGranted_KeepsCountingItsFailedReturn(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        var gate = new FinishedReadGate();
        await using var node = BuildNode(database, new ParkingClock(), outage, gate);
        var admission = await StartAsync(node, Waiting(2, null), cancellationToken);
        gate.HoldNext();
        var reading = admission.GetSnapshotAsync(cancellationToken);
        await gate.Arrived.WaitAsync(cancellationToken);
        var held = (await HoldAsync(admission, 1, cancellationToken))[0];
        await FailReturnAsync(held, outage);

        // Act
        gate.Open();
        var older = await reading;
        var unreturned = await admission.GetSnapshotAsync(cancellationToken);
        await held.DisposeAsync();
        var returned = await admission.GetSnapshotAsync(cancellationToken);

        // Assert
        Assert.Equal((0, 0), (older.Active, older.Unreturned));
        Assert.Equal((1, 1), (unreturned.Active, unreturned.Unreturned));
        Assert.Equal((0, 0), (returned.Active, returned.Unreturned));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_FailedReturnRecoveredByAnotherHost_StopsCountingIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var node = BuildNode(database, new ParkingClock(), outage);
        await using var peer = BuildNode(database, new ParkingClock());
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        await FailReturnAsync((await HoldAsync(admission, 1, cancellationToken))[0], outage);
        var other = peer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var orphan = Assert.Single(await other.GetOutstandingAsync(cancellationToken));

        // Act
        var before = await admission.GetSnapshotAsync(cancellationToken);
        var recovered = await other.RecoverAsync(orphan.Id, (_, _) => Task.FromResult(true), cancellationToken);
        var after = await admission.GetSnapshotAsync(cancellationToken);

        // Assert
        Assert.True(recovered);
        Assert.Equal((1, 1), (before.Active, before.Unreturned));
        Assert.Equal((0, 0), (after.Active, after.Unreturned));
    }

    private static async Task FailReturnAsync(
        IScimAdmissionLease held,
        ScimAdmissionOutage outage
    )
    {
        outage.Begin();
        var failed = await Record.ExceptionAsync(async () => await held.DisposeAsync());
        outage.End();
        if (failed is null)
        {
            throw new InvalidOperationException("The permit was returned although the store was unreachable.");
        }
    }

    /// <summary>
    /// A watching node with one read held after it fetched the state, while a second node goes on, queues a caller
    /// or renews its mark, and then stops. The capacity is free, so only the entry of the stopped node blocks it.
    /// </summary>
    private sealed class LateWatch : IAsyncDisposable
    {
        private readonly FinishedReadGate _gate;
        private readonly Task<ScimAdmissionSnapshot?> _reading;
        private readonly ServiceProvider _stopped;
        private readonly ServiceProvider _watcher;

        private LateWatch(
            ServiceProvider stopped,
            ServiceProvider watcher,
            ParkingClock clock,
            FinishedReadGate gate,
            Task<ScimAdmissionSnapshot?> reading
        )
        {
            _stopped = stopped;
            _watcher = watcher;
            Clock = clock;
            _gate = gate;
            _reading = reading;
        }

        internal ParkingClock Clock { get; }

        internal EfScimAdmissionCoordinator<Context> Admission
            => _watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        public async ValueTask DisposeAsync()
        {
            await _watcher.DisposeAsync();
            await _stopped.DisposeAsync();
        }

        internal static async Task<LateWatch> StartAsync(
            ScimTestDatabase database,
            bool queuedBeforeTheRead,
            bool snapshot,
            CancellationToken cancellationToken
        )
        {
            var stoppedClock = new ParkingClock();
            var stopped = BuildNode(database, stoppedClock);
            var leaving = await ScimAdmissionQueueSpecification<TServer>.StartAsync(
                stopped,
                Ordered(1, false),
                cancellationToken);

            var held = await HoldAsync(leaving, 1, cancellationToken);
            var waiting = queuedBeforeTheRead
                ? await QueueAsync(leaving, stoppedClock, 1, cancellationToken)
                : [];

            var clock = new ParkingClock();
            var gate = new FinishedReadGate();
            var watcher = BuildNode(database, clock, gate);
            gate.HoldNext();
            var reading = ReadAsync(
                watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>(),
                snapshot,
                cancellationToken);

            await gate.Arrived.WaitAsync(cancellationToken);
            if (queuedBeforeTheRead)
            {
                stoppedClock.Now += TimeSpan.FromMilliseconds(Renewal);
                await LookAgainAsync(waiting[0], stoppedClock, cancellationToken);
            }
            else
            {
                await QueueAsync(leaving, stoppedClock, 1, cancellationToken);
            }

            await held[0]
                .DisposeAsync();

            return new LateWatch(stopped, watcher, clock, gate, reading);
        }

        /// <summary>Lets the held read finish; returns its snapshot if it was one.</summary>
        internal Task<ScimAdmissionSnapshot?> FinishReadAsync()
        {
            _gate.Open();

            return _reading;
        }

        private static async Task<ScimAdmissionSnapshot?> ReadAsync(
            EfScimAdmissionCoordinator<Context> admission,
            bool snapshot,
            CancellationToken cancellationToken
        )
        {
            if (snapshot)
            {
                return await admission.GetSnapshotAsync(cancellationToken);
            }

            await using var entered = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
            if (entered is not null)
            {
                throw new InvalidOperationException("The held read entered although the capacity was occupied.");
            }

            return null;
        }
    }

    /// <summary>
    /// Holds one admission read of its node after the state was fetched and its connection was closed, so other
    /// reads and writes go on before the node processes that state.
    /// </summary>
    private sealed class FinishedReadGate : DbConnectionInterceptor
    {
        private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _holding;

        internal Task Arrived => _arrived.Task;

        internal void HoldNext() => Volatile.Write(ref _holding, 1);

        internal void Open() => _opened.TrySetResult();

        public override async Task ConnectionClosedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData
        )
        {
            if (Interlocked.Exchange(ref _holding, 0) == 1)
            {
                _arrived.TrySetResult();

                // WHY: A gate that is never opened fails the case instead of blocking the run.
                await _opened.Task.WaitAsync(TestContext.Current.CancellationToken);
            }
        }
    }
}
