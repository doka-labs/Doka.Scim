using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    private static TimeSpan Spacing => TimeSpan.FromMilliseconds(100);
    private static TimeSpan DefaultWait => TimeSpan.FromSeconds(1);

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ConfigureAsync_QueueOrderSwitchedWhileCallersWait_KeepsTheEntriesAndServesByTheNewOrder(
        int databaseLevel,
        int efLevel,
        bool newestFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Ordered(1, !newestFirst), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var waiting = await QueueApartAsync(admission, clock, 2, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);

        // Act
        await admission.ConfigureAsync(Ordered(1, newestFirst), cancellationToken);
        var after = await PendingAsync(node, cancellationToken);
        await held[0]
            .DisposeAsync();

        var (next, passedOver) = newestFirst
            ? (waiting[1], waiting[0])
            : (waiting[0], waiting[1]);

        passedOver = await LookAgainAsync(passedOver, clock, cancellationToken);
        var parkedInstead = clock.NextPark;
        next.Parked.Resume();
        var first = await SettledAsync(next.Entering, parkedInstead);
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);
        await ServeAsync([first], [passedOver], clock);

        // Assert
        Assert.Equal(2, before.Length);
        Assert.Equal(before[0].Deadline + Spacing, before[1].Deadline);
        Assert.Equal(before, after);
        Assert.Single(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfigureAsync_QueueOrderAndCapacityChangedWhileCallersWait_AdmitsOnlyTheAddedPermitByTheNewOrder(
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
        var waiting = await QueueApartAsync(admission, clock, 3, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);

        // Act
        await admission.ConfigureAsync(Ordered(2, true), cancellationToken);
        var after = await PendingAsync(node, cancellationToken);
        var oldest = await LookAgainAsync(waiting[0], clock, cancellationToken);
        var parkedInstead = clock.NextPark;
        waiting[2]
            .Parked
            .Resume();

        var newest = await SettledAsync(waiting[2].Entering, parkedInstead);
        var middle = await LookAgainAsync(waiting[1], clock, cancellationToken);
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);
        var remaining = await PendingAsync(node, cancellationToken);
        await ServeAsync([held[0], newest], [middle, oldest], clock);

        // Assert
        Assert.Equal(3, before.Length);
        Assert.Equal(before, after);
        Assert.Equal(2, outstanding.Length);
        Assert.Equal(before[..2], remaining);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfigureAsync_QueueOrderSwitched_AdmitsThePassedOverWaiterOneTickBeforeItsOriginalDeadline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var queueEntry = clock.Now;
        var (admission, passedOver, served) = await PassOverOldestAsync(node, clock, cancellationToken);
        clock.Now = queueEntry + DefaultWait - TimeSpan.FromTicks(1);

        // Act
        await served.DisposeAsync();
        var parkedAgain = clock.NextPark;
        passedOver.Parked.Resume();
        await using var granted = await SettledAsync(passedOver.Entering, parkedAgain);
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.NotNull(granted);
        Assert.Single(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfigureAsync_QueueOrderSwitched_Rejects503ForThePassedOverWaiterAtItsOriginalDeadline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var queueEntry = clock.Now;
        var (admission, passedOver, served) = await PassOverOldestAsync(node, clock, cancellationToken);
        clock.Now = queueEntry + DefaultWait;

        // Act
        await served.DisposeAsync();
        var parkedAgain = clock.NextPark;
        passedOver.Parked.Resume();
        var failureFailure = await Record.ExceptionAsync(() => SettledAsync(passedOver.Entering, parkedAgain));

        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Empty(outstanding);
    }

    /// <summary>
    /// Queues two callers oldest first, switches to newest first and serves the newest; returns the older waiter
    /// still parked and the permit that was served instead of it.
    /// </summary>
    private static async Task<(EfScimAdmissionCoordinator<Context> Admission,
            (Task<IScimAdmissionLease> Entering, ParkedTimer Parked) PassedOver, IScimAdmissionLease Served)>
        PassOverOldestAsync(
            ServiceProvider node,
            ParkingClock clock,
            CancellationToken cancellationToken
        )
    {
        var admission = await StartAsync(node, Ordered(1, false), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var waiting = await QueueApartAsync(admission, clock, 2, cancellationToken);
        await admission.ConfigureAsync(Ordered(1, true), cancellationToken);
        await held[0]
            .DisposeAsync();

        var passedOver = await LookAgainAsync(waiting[0], clock, cancellationToken);
        var parkedInstead = clock.NextPark;
        waiting[1]
            .Parked
            .Resume();

        return (admission, passedOver, await SettledAsync(waiting[1].Entering, parkedInstead));
    }

    private static ScimAdmissionOptions Ordered(
        int capacity,
        bool newestFirst
    ) => new()
    {
        Capacity = capacity,
        AllowWaiting = true,
        QueueCapacity = 3,
        NewestFirst = newestFirst,
    };

    /// <summary>Queues callers a fixed step apart, so every entry has its own deadline.</summary>
    private static async Task<List<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)>> QueueApartAsync(
        EfScimAdmissionCoordinator<Context> admission,
        ParkingClock clock,
        int count,
        CancellationToken cancellationToken
    )
    {
        var waiting = new List<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)>();
        for (var index = 0; index < count; index++)
        {
            waiting.AddRange(await QueueAsync(admission, clock, 1, cancellationToken));
            clock.Now += Spacing;
        }

        return waiting;
    }

    /// <summary>Lets a waiter look once more; returns it parked again and fails if the look ended its wait.</summary>
    private static async Task<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)> LookAgainAsync(
        (Task<IScimAdmissionLease> Entering, ParkedTimer Parked) waiter,
        ParkingClock clock,
        CancellationToken cancellationToken
    )
    {
        var parking = clock
            .ParkedAsync(cancellationToken)
            .AsTask();

        waiter.Parked.Resume();
        if (await Task.WhenAny(parking, waiter.Entering) != parking)
        {
            await (await waiter.Entering).DisposeAsync();
            throw new InvalidOperationException("The waiter was admitted although it had to keep waiting.");
        }

        return (waiter.Entering, await parking);
    }

    /// <summary>Reads the waiting entries in their stored order, each with its identity and deadline.</summary>
    private static async Task<(Guid Id, DateTimeOffset Deadline)[]> PendingAsync(
        ServiceProvider node,
        CancellationToken cancellationToken
    )
    {
        await using var scope = node.CreateAsyncScope();
        var state = await scope
            .ServiceProvider
            .GetRequiredService<Context>()
            .Set<ScimAdmissionState>()
            .AsNoTracking()
            .Select(row => row.State)
            .SingleAsync(cancellationToken);

        using var document = JsonDocument.Parse(state);

        return document
            .RootElement
            .GetProperty("Pending")
            .EnumerateArray()
            .Select(entry => (entry
                .GetProperty("Id")
                .GetGuid(), entry
                .GetProperty("Deadline")
                .GetDateTimeOffset()))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
