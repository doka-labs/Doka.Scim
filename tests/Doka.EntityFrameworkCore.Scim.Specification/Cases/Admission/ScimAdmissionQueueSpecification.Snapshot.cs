using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    [Theory]
    [DatabaseLines(5)]
    [DatabaseLines(-5)]
    public async Task EnterAsync_WallClockSetDuringTheWait_AdmitsTheWaiterOneTickBeforeItsDeadline(
        int databaseLevel,
        int efLevel,
        int minutes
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
        clock.WallClockOffset = TimeSpan.FromMinutes(minutes);
        clock.Now = queueEntry + DefaultWait - TimeSpan.FromTicks(1);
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
    [DatabaseLines(5)]
    [DatabaseLines(-5)]
    public async Task EnterAsync_WallClockSetDuringTheWait_Rejects503AtItsDeadline(
        int databaseLevel,
        int efLevel,
        int minutes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        await using var held = (await HoldAsync(admission, 1, cancellationToken))[0];
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);

        // Act
        clock.WallClockOffset = TimeSpan.FromMinutes(minutes);
        clock.Now = queueEntry + DefaultWait;
        var parkedAgain = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        var failure = await Record.ExceptionAsync(() => SettledAsync(waiting[0].Entering, parkedAgain));

        // Assert
        AssertOverloaded(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_CallersQueued_ShowsTheSharedScopeTheQueueAndTheOldestWaitOnEachHost(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        await using var peer = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var observer = peer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var held = await HoldAsync(admission, 1, cancellationToken);
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        await observer.GetSnapshotAsync(cancellationToken);
        clock.Now += TimeSpan.FromMilliseconds(300);

        // Act
        var own = await admission.GetSnapshotAsync(cancellationToken);
        var foreign = await observer.GetSnapshotAsync(cancellationToken);
        await ServeAsync(held, waiting, clock);

        // Assert
        Assert.Equal(
            new ScimAdmissionSnapshot(1, 1, 0, 0, 1)
            {
                Scope = ScimAdmissionScope.Installation,
                Queue = new ScimAdmissionQueuePolicy(1, false, false, DefaultWait),
                OldestWait = TimeSpan.FromMilliseconds(300),
            },
            own);

        Assert.Equal(own, foreign);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_LimitsReducedBelowTheOccupancy_ShowsTheExcess(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(3, 3), cancellationToken);
        var held = await HoldAsync(admission, 3, cancellationToken);
        var waiting = await QueueAsync(admission, clock, 3, cancellationToken);

        // Act
        await admission.ConfigureAsync(Waiting(1, 2), cancellationToken);
        var reduced = await admission.GetSnapshotAsync(cancellationToken);
        await admission.ConfigureAsync(new ScimAdmissionOptions { Capacity = 3 }, cancellationToken);
        var disabled = await admission.GetSnapshotAsync(cancellationToken);
        await ServeAsync(held, waiting, clock);

        // Assert
        Assert.Equal(new ScimAdmissionQueuePolicy(2, true, false, DefaultWait), reduced.Queue);
        Assert.Equal((2, 1), (reduced.ActiveAboveLimit, reduced.WaitingAboveLimit));
        Assert.Null(disabled.Queue);
        Assert.Equal((0, 3), (disabled.ActiveAboveLimit, disabled.WaitingAboveLimit));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_ReturnOfAPermitFailed_CountsItUntilTheReturnIsRecorded(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var node = BuildNode(database, new ParkingClock(), outage);
        var admission = await StartAsync(node, Waiting(2, null), cancellationToken);
        var held = await HoldAsync(admission, 2, cancellationToken);
        outage.Begin();
        var failed = await Record.ExceptionAsync(async () => await held[0]
            .DisposeAsync());

        Assert.NotNull(failed);
        outage.End();

        // Act
        var unreturned = await admission.GetSnapshotAsync(cancellationToken);
        await held[0]
            .DisposeAsync();

        var returned = await admission.GetSnapshotAsync(cancellationToken);
        await held[1]
            .DisposeAsync();

        // Assert
        Assert.Equal((2, 1), (unreturned.Active, unreturned.Unreturned));
        Assert.Equal((1, 0), (returned.Active, returned.Unreturned));
    }
}
