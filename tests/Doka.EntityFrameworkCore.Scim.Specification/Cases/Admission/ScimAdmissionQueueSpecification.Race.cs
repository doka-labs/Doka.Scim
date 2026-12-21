using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_ReleaseCancellationExpiryAndNewcomerRace_AdmitsOnlyTheValidWaiterAndLosesNoRelease(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        var line = new StartingLine();
        await using var node = BuildNode(database, clock, line);
        await using var peer = BuildNode(database, clock, line);
        var admission = await StartAsync(node, Ordered(1, false), cancellationToken);
        var newcomers = peer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var held = await HoldAsync(admission, 1, cancellationToken);
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var expiring = await QueueApartAsync(admission, clock, 1, cancellationToken);
        var aborting = await QueueApartAsync(admission, clock, 1, abort.Token);
        var valid = await QueueApartAsync(admission, clock, 1, cancellationToken);
        clock.Now = (await PendingAsync(node, cancellationToken))[0].Deadline;

        // Act
        line.Arm(5);
        var releasing = held[0]
            .DisposeAsync()
            .AsTask();

        expiring[0]
            .Parked
            .Resume();

        var cancelling = abort.CancelAsync();
        valid[0]
            .Parked
            .Resume();

        var bypassing = await newcomers.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await Task.WhenAll(releasing, cancelling);
        var expired = await Record.ExceptionAsync(() => EndedAsync(expiring[0].Entering, cancellationToken));
        var aborted = await Record.ExceptionAsync(() => EndedAsync(aborting[0].Entering, cancellationToken));
        var granted = await LookUntilSettledAsync(valid[0].Entering, clock, cancellationToken);
        var occupied = await admission.GetOutstandingAsync(cancellationToken);
        var stillWaiting = await PendingAsync(node, cancellationToken);
        await granted.DisposeAsync();

        // Assert
        AssertOverloaded(expired);
        Assert.IsType<OperationCanceledException>(aborted, exactMatch: false);
        Assert.Null(bypassing);
        Assert.Single(occupied);
        Assert.Empty(stillWaiting);
        await AssertReusableAsync(newcomers, cancellationToken);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task TryEnterAsync_ReleaseCommittedBeforeTheNewcomerReads_LeavesThePermitToTheQueuedWaiter(
        int databaseLevel,
        int efLevel,
        bool newestFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        var gate = new ReadGate();
        await using var node = BuildNode(database, clock);
        await using var peer = BuildNode(database, clock, gate);
        var admission = await StartAsync(node, Ordered(1, newestFirst), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var waiting = await QueueApartAsync(admission, clock, 2, cancellationToken);
        var (next, other) = newestFirst
            ? (waiting[1], waiting[0])
            : (waiting[0], waiting[1]);

        // Act
        gate.Close();
        var newcomer = peer
            .GetRequiredService<EfScimAdmissionCoordinator<Context>>()
            .TryEnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        await gate.Arrived.WaitAsync(cancellationToken);
        await held[0]
            .DisposeAsync();

        gate.Open();
        var bypassing = await newcomer;
        other = await LookAgainAsync(other, clock, cancellationToken);
        var parkedInstead = clock.NextPark;
        next.Parked.Resume();
        var granted = await SettledAsync(next.Entering, parkedInstead);
        var occupied = await admission.GetOutstandingAsync(cancellationToken);
        await ServeAsync([granted], [other], clock);

        // Assert
        Assert.Null(bypassing);
        Assert.Single(occupied);
    }

    private static void AssertOverloaded(
        Exception? failure
    )
    {
        var overloaded = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(503, overloaded.Status);
        Assert.Null(overloaded.ScimType);
        Assert.Equal(Occupied, overloaded.Message);
    }

    /// <summary>
    /// Proves that no permit is left occupied: the ledger is empty and its capacity can be taken again.
    /// </summary>
    private static async Task AssertReusableAsync(
        EfScimAdmissionCoordinator<Context> admission,
        CancellationToken cancellationToken
    )
    {
        Assert.Empty(await admission.GetOutstandingAsync(cancellationToken));
        await using var reused = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        Assert.NotNull(reused);
    }

    // WHY: A waiter that keeps waiting although its wait had to end fails the case instead of blocking the run.
    private static Task<IScimAdmissionLease> EndedAsync(
        Task<IScimAdmissionLease> entering,
        CancellationToken cancellationToken
    ) => entering.WaitAsync(cancellationToken);

    /// <summary>Resumes a waiter every time it parks again, until its wait ends.</summary>
    private static async Task<IScimAdmissionLease> LookUntilSettledAsync(
        Task<IScimAdmissionLease> entering,
        ParkingClock clock,
        CancellationToken cancellationToken
    )
    {
        using var settled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        while (true)
        {
            var parking = clock
                .ParkedAsync(settled.Token)
                .AsTask();

            if (await Task.WhenAny(entering, parking) == entering)
            {
                await settled.CancelAsync();
                return await entering;
            }

            (await parking).Resume();
        }
    }
}
