using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ConfigureAsync_QueueReducedBelowTheWaitingEntries_KeepsThemAndRejectsNewOnes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, 2), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var waiting = await QueueApartAsync(admission, clock, 2, cancellationToken);
        var before = await PendingAsync(node, cancellationToken);

        // Act
        await admission.ConfigureAsync(Waiting(1, 1), cancellationToken);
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
}
