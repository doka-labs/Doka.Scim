using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    private const int ShorterWait = 100;
    private const int LongerWait = 60_000;

    [Theory]
    [DatabaseLines(ShorterWait)]
    [DatabaseLines(LongerWait)]
    public async Task ConfigureAsync_MaximumWaitChangedWhileACallerWaits_AdmitsItOneTickBeforeItsOriginalDeadline(
        int databaseLevel,
        int efLevel,
        int changedWait
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);

        // Act
        await admission.ConfigureAsync(WaitingFor(changedWait), cancellationToken);
        var after = await PendingAsync(node, cancellationToken);
        clock.Now = queueEntry + DefaultWait - TimeSpan.FromTicks(1);
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        await using var granted = await SettledAsync(waiting[0].Entering, parkedAgain);

        // Assert
        Assert.Equal(
            queueEntry + DefaultWait,
            Assert.Single(before)
                .Deadline);

        Assert.Equal(before, after);
        Assert.NotNull(granted);
    }

    [Theory]
    [DatabaseLines(ShorterWait)]
    [DatabaseLines(LongerWait)]
    public async Task ConfigureAsync_MaximumWaitChangedWhileACallerWaits_Rejects503AtItsOriginalDeadline(
        int databaseLevel,
        int efLevel,
        int changedWait
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);

        // Act
        await admission.ConfigureAsync(WaitingFor(changedWait), cancellationToken);
        clock.Now = queueEntry + DefaultWait;
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        var failureFailure = await Record.ExceptionAsync(() => SettledAsync(waiting[0].Entering, parkedAgain));

        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Empty(outstanding);
    }

    [Theory]
    [DatabaseLines(ShorterWait)]
    [DatabaseLines(LongerWait)]
    public async Task ConfigureAsync_MaximumWaitChanged_StoresTheNewDeadlineOnlyForLaterEntries(
        int databaseLevel,
        int efLevel,
        int changedWait
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, 2), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var earlierEntry = clock.Now;
        var waiting = await QueueApartAsync(admission, clock, 1, cancellationToken);

        // Act
        await admission.ConfigureAsync(WaitingFor(changedWait), cancellationToken);
        var laterEntry = clock.Now;
        waiting.AddRange(await QueueAsync(admission, clock, 1, cancellationToken));
        var pending = await PendingAsync(node, cancellationToken);
        await ServeAsync(held, waiting, clock);

        // Assert
        Assert.Equal(2, pending.Length);
        Assert.Equal(earlierEntry + DefaultWait, pending[0].Deadline);
        Assert.Equal(laterEntry + TimeSpan.FromMilliseconds(changedWait), pending[1].Deadline);
    }

    [Theory]
    [DatabaseLines(ShorterWait)]
    [DatabaseLines(LongerWait)]
    public async Task ConfigureAsync_MaximumWaitChanged_AdmitsALaterWaiterOneTickBeforeTheNewDeadline(
        int databaseLevel,
        int efLevel,
        int changedWait
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        await admission.ConfigureAsync(WaitingFor(changedWait), cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        clock.Now = queueEntry + TimeSpan.FromMilliseconds(changedWait) - TimeSpan.FromTicks(1);

        // Act
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        await using var granted = await SettledAsync(waiting[0].Entering, parkedAgain);
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.NotNull(granted);
        Assert.Single(outstanding);
    }

    [Theory]
    [DatabaseLines(ShorterWait)]
    [DatabaseLines(LongerWait)]
    public async Task ConfigureAsync_MaximumWaitChanged_Rejects503ForALaterWaiterAtTheNewDeadline(
        int databaseLevel,
        int efLevel,
        int changedWait
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        await admission.ConfigureAsync(WaitingFor(changedWait), cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        clock.Now = queueEntry + TimeSpan.FromMilliseconds(changedWait);

        // Act
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        var failureFailure = await Record.ExceptionAsync(() => SettledAsync(waiting[0].Entering, parkedAgain));

        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Empty(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_WaiterLooksAgainWhileTimePasses_AdmitsItOneTickBeforeItsOriginalDeadline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);

        // Act
        var waiter = await LookAgainOverTimeAsync(waiting[0], clock, 3, cancellationToken);
        var after = await PendingAsync(node, cancellationToken);
        clock.Now = queueEntry + DefaultWait - TimeSpan.FromTicks(1);
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiter.Parked.Resume();
        await using var granted = await SettledAsync(waiter.Entering, parkedAgain);

        // Assert
        Assert.Equal(
            queueEntry + DefaultWait,
            Assert.Single(before)
                .Deadline);

        Assert.Equal(before, after);
        Assert.NotNull(granted);
    }

    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_WaiterLooksAgainWhileTimePasses_Rejects503AtItsOriginalDeadline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);

        // Act
        var waiter = await LookAgainOverTimeAsync(waiting[0], clock, 3, cancellationToken);
        clock.Now = queueEntry + DefaultWait;
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiter.Parked.Resume();
        var failureFailure = await Record.ExceptionAsync(() => SettledAsync(waiter.Entering, parkedAgain));

        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Empty(outstanding);
    }

    private static ScimAdmissionOptions WaitingFor(
        int milliseconds
    ) => new()
    {
        Capacity = 1,
        AllowWaiting = true,
        QueueCapacity = 2,
        MaximumWait = TimeSpan.FromMilliseconds(milliseconds),
    };

    /// <summary>Lets a waiter look again several times, a fixed step later each time, while it keeps waiting.</summary>
    private static async Task<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)> LookAgainOverTimeAsync(
        (Task<IScimAdmissionLease> Entering, ParkedTimer Parked) waiter,
        ParkingClock clock,
        int looks,
        CancellationToken cancellationToken
    )
    {
        for (var look = 0; look < looks; look++)
        {
            clock.Now += Spacing;
            waiter = await LookAgainAsync(waiter, clock, cancellationToken);
        }

        return waiter;
    }
}
