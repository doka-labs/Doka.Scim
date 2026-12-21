namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_CoordinationStoreUnreachableWhileWaiting_FailsTheWaiterWithoutAdmittingIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        var outage = new ScimAdmissionOutage();
        await using var observer = BuildNode(database, clock);
        await using var failing = BuildNode(database, clock, outage);
        var observed = await StartAsync(observer, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(observed, 1, cancellationToken);
        var waiting = await QueueAsync(
            failing.GetRequiredService<EfScimAdmissionCoordinator<Context>>(),
            clock,
            1,
            cancellationToken);

        // Act
        outage.Begin();
        var parkedInstead = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        var failure = await Record.ExceptionAsync(() => SettledAsync(waiting[0].Entering, parkedInstead));
        var duringOutage = await observed.GetOutstandingAsync(cancellationToken);
        outage.End();
        await held[0]
            .DisposeAsync();

        var afterReturn = await observed.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.Equal(
            ScimAdmissionOutage.Detail,
            Assert.IsType<DbException>(failure, exactMatch: false)
                .Message);

        Assert.Single(duringOutage);
        Assert.Empty(afterReturn);
    }
}
