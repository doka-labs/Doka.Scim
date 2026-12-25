using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    private const int Unset = 0;

    [Theory]
    [DatabaseLines(1, 2, 1)]
    [DatabaseLines(2, Unset, Unset)]
    [DatabaseLines(1, 2, Unset)]
    public async Task ConfigureAsync_QueueReducedBelowTheWaitingEntries_KeepsThemAndRejectsNewOnes(
        int databaseLevel,
        int efLevel,
        int capacity,
        int queueCapacity,
        int reducedQueueCapacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(capacity, Explicit(queueCapacity)), cancellationToken);
        var held = await HoldAsync(admission, capacity, cancellationToken);
        var waiting = await QueueApartAsync(admission, clock, 2, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);

        // Act
        await admission.ConfigureAsync(Waiting(1, Explicit(reducedQueueCapacity)), cancellationToken);
        var kept = await PendingAsync(node, cancellationToken);
        var parkedInstead = clock.NextPark;
        var entering = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        var failureFailure = await Record.ExceptionAsync(() => SettledAsync(entering, parkedInstead));
        var afterRejection = await PendingAsync(node, cancellationToken);
        await ServeAsync(held, waiting, clock);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(2, before.Length);
        Assert.Equal(before, kept);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Equal(before, afterRejection);
    }

    [Theory]
    [DatabaseLines(1, Unset, 2, Unset, 2)]
    [DatabaseLines(1, 1, 2, 1, 1)]
    [DatabaseLines(1, 3, 1, Unset, 1)]
    public async Task ConfigureAsync_CapacityOrQueueOverrideChanged_QueuesUpToTheNewEffectiveLimit(
        int databaseLevel,
        int efLevel,
        int capacity,
        int queueCapacity,
        int changedCapacity,
        int changedQueueCapacity,
        int expectedWaiting
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(capacity, Explicit(queueCapacity)), cancellationToken);
        await admission.ConfigureAsync(Waiting(changedCapacity, Explicit(changedQueueCapacity)), cancellationToken);

        var held = await HoldAsync(admission, changedCapacity, cancellationToken);

        // Act
        var waiting = await QueueApartAsync(admission, clock, expectedWaiting, cancellationToken);
        var parkedInstead = clock.NextPark;
        var entering = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        var beyond = await Record.ExceptionAsync(() => SettledAsync(entering, parkedInstead));
        var pending = await PendingAsync(node, cancellationToken);
        await ServeAsync(held, waiting, clock);

        // Assert
        Assert.Equal(expectedWaiting, pending.Length);
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(beyond)
                .Status);
    }

    private static int? Explicit(
        int queueCapacity
    ) => queueCapacity == Unset
        ? null
        : queueCapacity;
}
