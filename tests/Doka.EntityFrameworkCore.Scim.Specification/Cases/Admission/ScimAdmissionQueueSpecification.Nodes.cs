using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    private const int MinutesBehind = -10;
    private const int MinutesAhead = 10;

    // WHY: With the default wait of one second a host renews its mark every 125 ms and counts as gone after four
    // missed renewals. A waiter that last looked 800 ms into its wait has 200 ms left, which is the shorter bound.
    private const int StaleBound = 500;
    private const int LateLook = 800;
    private const int LeftAfterLateLook = 200;

    [Theory]
    [DatabaseLines(0, StaleBound, false)]
    [DatabaseLines(0, StaleBound, true)]
    [DatabaseLines(LateLook, LeftAfterLateLook, false)]
    [DatabaseLines(LateLook, LeftAfterLateLook, true)]
    public async Task TryEnterAsync_WaiterOfAStoppedNodeWatchedOneTickLessThanTheBound_KeepsTheEntryAndIsRefused(
        int databaseLevel,
        int efLevel,
        int lastLook,
        int bound,
        bool newestFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var stopped = BuildNode(database, clock);
        var queued = await QueueOnStoppedNodeAsync(stopped, clock, lastLook, newestFirst, cancellationToken);
        var watcherClock = new ParkingClock { Now = clock.Now + TimeSpan.FromMinutes(MinutesAhead) };
        await using var watcher = BuildNode(database, watcherClock);
        var admission = watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        var firstLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watcherClock.Now += TimeSpan.FromMilliseconds(bound) - TimeSpan.FromTicks(1);
        var lastRefused = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var after = await PendingAsync(watcher, cancellationToken);
        await ServeAsync([], [queued.Waiter], clock);

        // Assert
        Assert.Null(firstLook);
        Assert.Null(lastRefused);
        Assert.Single(queued.Pending);
        Assert.Equal(queued.Pending, after);
    }

    [Theory]
    [DatabaseLines(0, StaleBound, false)]
    [DatabaseLines(0, StaleBound, true)]
    [DatabaseLines(LateLook, LeftAfterLateLook, false)]
    [DatabaseLines(LateLook, LeftAfterLateLook, true)]
    public async Task TryEnterAsync_WaiterOfAStoppedNodeWatchedForTheBound_RemovesTheEntryAndTakesThePermit(
        int databaseLevel,
        int efLevel,
        int lastLook,
        int bound,
        bool newestFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var stopped = BuildNode(database, clock);
        var queued = await QueueOnStoppedNodeAsync(stopped, clock, lastLook, newestFirst, cancellationToken);
        var watcherClock = new ParkingClock { Now = clock.Now + TimeSpan.FromMinutes(MinutesBehind) };
        await using var watcher = BuildNode(database, watcherClock);
        var admission = watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        var firstLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watcherClock.Now += TimeSpan.FromMilliseconds(bound);
        await using var taken = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var pending = await PendingAsync(watcher, cancellationToken);
        var parkedAgain = clock.NextPark;
        queued.Waiter.Parked.Resume();
        var returned = await Record.ExceptionAsync(() => SettledAsync(queued.Waiter.Entering, parkedAgain));
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.Null(firstLook);
        Assert.NotNull(taken);
        Assert.Empty(pending);
        AssertOverloaded(returned);
        Assert.Single(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task TryEnterAsync_WatcherReplacedDuringItsWatch_TheNewWatcherKeepsTheEntryBeforeItsOwnBound(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var (stopped, watcher, watcherClock, queued) = await ArrangeReplacedWatcherAsync(database, cancellationToken);
        await using var stoppedNode = stopped;
        await using var watcherNode = watcher;
        var admission = watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        var firstLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watcherClock.Now += TimeSpan.FromMilliseconds(StaleBound) - TimeSpan.FromTicks(1);
        await using var lastLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var pending = await PendingAsync(watcher, cancellationToken);

        // Assert
        Assert.Null(firstLook);
        Assert.Null(lastLook);
        Assert.Equal(queued, pending);
    }

    [Theory]
    [DatabaseLines]
    public async Task TryEnterAsync_WatcherReplacedDuringItsWatch_TheNewWatcherRemovesTheEntryAtItsOwnBound(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var (stopped, watcher, watcherClock, _) = await ArrangeReplacedWatcherAsync(database, cancellationToken);
        await using var stoppedNode = stopped;
        await using var watcherNode = watcher;
        var admission = watcher.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        var firstLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        watcherClock.Now += TimeSpan.FromMilliseconds(StaleBound);
        await using var lastLook = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var pending = await PendingAsync(watcher, cancellationToken);

        // Assert
        Assert.Null(firstLook);
        Assert.NotNull(lastLook);
        Assert.Empty(pending);
    }

    /// <summary>
    /// Queues an entry on a stopped node, lets a first watcher look at it until one tick before its bound, and
    /// starts the node that replaces that watcher at the same time.
    /// </summary>
    private static async Task<(ServiceProvider Stopped, ServiceProvider Watcher, ParkingClock WatcherClock,
        (Guid Id, DateTimeOffset Deadline)[] Pending)> ArrangeReplacedWatcherAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    )
    {
        var clock = new ParkingClock();
        var stopped = BuildNode(database, clock);
        try
        {
            var queued = await QueueOnStoppedNodeAsync(stopped, clock, 0, false, cancellationToken);
            var firstClock = new ParkingClock();
            await using (var first = BuildNode(database, firstClock))
            {
                var replaced = first.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
                await RequireQueuedAsync(replaced, cancellationToken);
                firstClock.Now += TimeSpan.FromMilliseconds(StaleBound) - TimeSpan.FromTicks(1);
                await RequireQueuedAsync(replaced, cancellationToken);
            }

            var watcherClock = new ParkingClock { Now = firstClock.Now };

            return (stopped, BuildNode(database, watcherClock), watcherClock, queued.Pending);
        }
        catch
        {
            await stopped.DisposeAsync();
            throw;
        }
    }

    private static async Task RequireQueuedAsync(
        EfScimAdmissionCoordinator<Context> admission,
        CancellationToken cancellationToken
    )
    {
        await using var look = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        if (look is not null)
        {
            throw new InvalidOperationException("The replaced watcher entered although the entry was still queued.");
        }
    }

    [Theory]
    [DatabaseLines(MinutesBehind, false)]
    [DatabaseLines(MinutesBehind, true)]
    [DatabaseLines(MinutesAhead, false)]
    [DatabaseLines(MinutesAhead, true)]
    public async Task EnterAsync_PeerWithSkewedClockKeepsLooking_AdmitsTheWaiterOneTickBeforeItsOriginalDeadline(
        int databaseLevel,
        int efLevel,
        int skewMinutes,
        bool newestFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Ordered(1, newestFirst), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);
        var peerClock = new ParkingClock { Now = queueEntry + TimeSpan.FromMinutes(skewMinutes) };
        await using var peer = BuildNode(database, peerClock);
        var peers = peer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        var waiter = await WaitWhilePeerLooksAsync(
            waiting[0],
            clock,
            (peers, peerClock),
            newestFirst,
            cancellationToken);

        Advance(clock, peerClock, queueEntry + DefaultWait - TimeSpan.FromTicks(1) - clock.Now);
        await held[0]
            .DisposeAsync();

        var bypassing = await peers.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var after = await PendingAsync(node, cancellationToken);
        var parkedAgain = clock.NextPark;
        waiter.Parked.Resume();
        await using var granted = await SettledAsync(waiter.Entering, parkedAgain);

        // Assert
        Assert.Null(bypassing);
        Assert.Equal(
            queueEntry + DefaultWait,
            Assert.Single(before)
                .Deadline);

        Assert.Equal(before, after);
        Assert.NotNull(granted);
    }

    [Theory]
    [DatabaseLines(MinutesBehind, false)]
    [DatabaseLines(MinutesBehind, true)]
    [DatabaseLines(MinutesAhead, false)]
    [DatabaseLines(MinutesAhead, true)]
    public async Task EnterAsync_PeerWithSkewedClockKeepsLooking_Rejects503AtTheOriginalDeadline(
        int databaseLevel,
        int efLevel,
        int skewMinutes,
        bool newestFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Ordered(1, newestFirst), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);
        var peerClock = new ParkingClock { Now = queueEntry + TimeSpan.FromMinutes(skewMinutes) };
        await using var peer = BuildNode(database, peerClock);
        var peers = peer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        var waiter = await WaitWhilePeerLooksAsync(
            waiting[0],
            clock,
            (peers, peerClock),
            newestFirst,
            cancellationToken);

        var afterPeer = await PendingAsync(node, cancellationToken);
        Advance(clock, peerClock, queueEntry + DefaultWait - clock.Now);
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiter.Parked.Resume();
        var failure = await Record.ExceptionAsync(() => SettledAsync(waiter.Entering, parkedAgain));
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.Equal(before, afterPeer);
        AssertOverloaded(failure);
        Assert.Empty(outstanding);
    }

    private static void Advance(
        ParkingClock clock,
        ParkingClock peerClock,
        TimeSpan step
    )
    {
        clock.Now += step;
        peerClock.Now += step;
    }

    /// <summary>
    /// Lets 900 ms pass on both nodes in three steps. In each step the waiter looks again, which renews the mark
    /// of its host, and the peer looks for capacity and writes the policy again while the capacity is occupied.
    /// </summary>
    private static async Task<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)> WaitWhilePeerLooksAsync(
        (Task<IScimAdmissionLease> Entering, ParkedTimer Parked) waiter,
        ParkingClock clock,
        (EfScimAdmissionCoordinator<Context> Admission, ParkingClock Clock) peer,
        bool newestFirst,
        CancellationToken cancellationToken
    )
    {
        for (var step = 0; step < 3; step++)
        {
            Advance(clock, peer.Clock, TimeSpan.FromMilliseconds(300));
            waiter = await LookAgainAsync(waiter, clock, cancellationToken);
            await using (var look = await peer.Admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken))
            {
                if (look is not null)
                {
                    throw new InvalidOperationException("The peer entered although the waiter was still queued.");
                }
            }

            await peer.Admission.ConfigureAsync(Ordered(1, newestFirst), cancellationToken);
        }

        return waiter;
    }

    /// <summary>
    /// Queues one caller on a node that looks a last time after the given milliseconds and then never again, the
    /// way a node that stopped leaves its waiter behind. The occupied permit is returned, so only the entry
    /// stands between a later caller and the capacity. Returns the waiter and the stored entry.
    /// </summary>
    private static async Task<((Task<IScimAdmissionLease> Entering, ParkedTimer Parked) Waiter,
        (Guid Id, DateTimeOffset Deadline)[] Pending)> QueueOnStoppedNodeAsync(
        ServiceProvider stopped,
        ParkingClock clock,
        int lastLook,
        bool newestFirst,
        CancellationToken cancellationToken
    )
    {
        var admission = await StartAsync(stopped, Ordered(1, newestFirst), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var waiter = (await QueueAsync(admission, clock, 1, cancellationToken))[0];
        if (lastLook != 0)
        {
            clock.Now += TimeSpan.FromMilliseconds(lastLook);
            waiter = await LookAgainAsync(waiter, clock, cancellationToken);
        }

        await held[0]
            .DisposeAsync();

        return (waiter, await PendingAsync(stopped, cancellationToken));
    }
}
