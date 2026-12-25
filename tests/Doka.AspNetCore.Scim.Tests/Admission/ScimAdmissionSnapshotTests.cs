using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed class ScimAdmissionSnapshotTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";

    public static TheoryData<ScimAdmissionUse, int, int, int> Uses => new()
    {
        { ScimAdmissionUse.Request, 1, 0, 0 },
        { ScimAdmissionUse.Worker, 0, 1, 0 },
        { ScimAdmissionUse.SerialReservation, 0, 0, 1 },
    };

    [Fact]
    public void GetSnapshot_NothingHeld_ShowsTheCapacityAndNoOccupancy()
    {
        // Arrange
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 5 }, TimeProvider.System);

        // Act
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(5, 0, 0, 0, 0), snapshot);
        Assert.Equal(0, snapshot.Active);
    }

    [Theory]
    [MemberData(nameof(Uses))]
    public void GetSnapshot_OnePermitHeld_CountsItUnderItsUseOnly(
        ScimAdmissionUse use,
        int requests,
        int workers,
        int reservations
    )
    {
        // Arrange
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 5 }, TimeProvider.System);
        using var held = admission.TryEnter(use);

        // Act
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.NotNull(held);
        Assert.Equal(new ScimAdmissionSnapshot(5, requests, workers, reservations, 0), snapshot);
        Assert.Equal(1, snapshot.Active);
    }

    [Theory]
    [MemberData(nameof(Uses))]
    public void GetSnapshot_PermitReturned_NoLongerCountsIt(
        ScimAdmissionUse use,
        int requests,
        int workers,
        int reservations
    )
    {
        // Arrange
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 5 }, TimeProvider.System);
        var held = admission.TryEnter(use);
        var whileHeld = admission.GetSnapshot();

        // Act
        held?.Dispose();
        held?.Dispose();
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(5, requests, workers, reservations, 0), whileHeld);
        Assert.Equal(new ScimAdmissionSnapshot(5, 0, 0, 0, 0), snapshot);
    }

    [Theory]
    [MemberData(nameof(Uses))]
    public void TryEnter_OnePermitOfEachUseFillsTheCapacity_GrantsNoFurtherPermitOfAnyUse(
        ScimAdmissionUse use,
        int requests,
        int workers,
        int reservations
    )
    {
        // Arrange
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 3 }, TimeProvider.System);
        using var request = admission.TryEnter(ScimAdmissionUse.Request);
        using var worker = admission.TryEnter(ScimAdmissionUse.Worker);
        using var reservation = admission.TryEnter(ScimAdmissionUse.SerialReservation);

        // Act
        using var beyond = admission.TryEnter(use);
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.Null(beyond);
        Assert.Equal(new ScimAdmissionSnapshot(3, 1, 1, 1, 0), snapshot);
        Assert.Equal(3, snapshot.Active);
        Assert.Equal(1, requests + workers + reservations);
    }

    [Theory]
    [MemberData(nameof(Uses))]
    public void TryEnter_TwoOfThreePermitsHeldByOtherUses_GrantsTheLastPermitToAnyUse(
        ScimAdmissionUse use,
        int requests,
        int workers,
        int reservations
    )
    {
        // Arrange
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 3 }, TimeProvider.System);
        using var first = admission.TryEnter(ScimAdmissionUse.Worker);
        using var second = admission.TryEnter(ScimAdmissionUse.SerialReservation);

        // Act
        using var last = admission.TryEnter(use);
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.NotNull(last);
        Assert.Equal(new ScimAdmissionSnapshot(3, requests, 1 + workers, 1 + reservations, 0), snapshot);
    }

    [Theory]
    [MemberData(nameof(Uses))]
    public async Task GetSnapshot_EntryQueuedThenServed_CountsItAsWaitingAndThenUnderItsUse(
        ScimAdmissionUse use,
        int requests,
        int workers,
        int reservations
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,

                // WHY: Long enough that only the returned permit serves the queued entry, and short enough to end
                // a defect.
                MaximumWait = TimeSpan.FromMinutes(1),
            },
            TimeProvider.System);

        var holder = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var entering = admission
            .EnterAsync(use, cancellationToken)
            .AsTask();

        var queued = admission.GetSnapshot();

        // Act
        await Assert
            .IsType<IScimAdmissionLease>(holder, exactMatch: false)
            .DisposeAsync();

        await using var served = await entering;
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(1, 1, 0, 0, 1), ScimAdmissionCounts.Of(queued));
        Assert.Equal(
            new ScimAdmissionSnapshot(1, requests, workers, reservations, 0),
            ScimAdmissionCounts.Of(snapshot));
    }

    [Fact]
    public async Task GetSnapshot_QueuedEntryRejectedAtItsDeadline_CountsNeitherAWaiterNorAPermitForIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                MaximumWait = TimeSpan.FromMinutes(1),
            },
            clock);

        await using var holder = await admission.TryEnterAsync(ScimAdmissionUse.SerialReservation, cancellationToken);

        var entering = admission
            .EnterAsync(ScimAdmissionUse.Worker, cancellationToken)
            .AsTask();

        // Act
        clock.Jump(TimeSpan.FromMinutes(1));
        var error = await Record.ExceptionAsync(() => entering);
        var snapshot = admission.GetSnapshot();

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, rejected.Status);
        Assert.Null(rejected.ScimType);
        Assert.Equal(Occupied, rejected.Message);
        Assert.Equal(new ScimAdmissionSnapshot(1, 0, 0, 1, 0), ScimAdmissionCounts.Of(snapshot));
    }

    [Fact]
    public async Task GetSnapshot_CallerQueued_ShowsTheHostScopeTheQueueAndTheOldestWait()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                QueueCapacity = 3,
                NewestFirst = true,
                MaximumWait = TimeSpan.FromMinutes(1),
            },
            clock);

        var holder = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var entering = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Jump(TimeSpan.FromSeconds(20));

        // Act
        var snapshot = admission.GetSnapshot();
        holder?.Dispose();
        await using var served = await entering;

        // Assert
        Assert.Equal(ScimAdmissionScope.Host, snapshot.Scope);
        Assert.Equal(new ScimAdmissionQueuePolicy(3, true, true, TimeSpan.FromMinutes(1)), snapshot.Queue);

        // WHY: The clock jumps, but between the jumps it also runs with the real time.
        Assert.InRange(snapshot.OldestWait ?? TimeSpan.Zero, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(50));

        Assert.Equal((0, 0, 0), (snapshot.ActiveAboveLimit, snapshot.WaitingAboveLimit, snapshot.Unreturned));
    }

    [Fact]
    public void GetSnapshot_QueueCapacityUnset_ShowsTheLimitDerivedFromTheCapacity()
    {
        // Arrange
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 7,
                AllowWaiting = true,
            },
            TimeProvider.System);

        // Act
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.Equal(new ScimAdmissionQueuePolicy(7, false, false, TimeSpan.FromSeconds(1)), snapshot.Queue);
        Assert.Null(snapshot.OldestWait);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public async Task Enter_UndefinedUse_IsRefusedWithoutOccupyingAPermit(
        int undefined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 1 }, TimeProvider.System);
        var use = (ScimAdmissionUse)undefined;

        // Act
        var immediate = Record.Exception(() => admission.TryEnter(use));
        var attempted = await Record.ExceptionAsync(async () => await admission.TryEnterAsync(use, cancellationToken));
        var entered = await Record.ExceptionAsync(async () => await admission.EnterAsync(use, cancellationToken));
        var snapshot = admission.GetSnapshot();

        // Assert
        Assert.Equal(
            "use",
            Assert.IsType<ArgumentOutOfRangeException>(immediate)
                .ParamName);

        Assert.Equal(
            "use",
            Assert.IsType<ArgumentOutOfRangeException>(attempted)
                .ParamName);

        Assert.Equal(
            "use",
            Assert.IsType<ArgumentOutOfRangeException>(entered)
                .ParamName);

        Assert.Equal(new ScimAdmissionSnapshot(1, 0, 0, 0, 0), snapshot);
    }
}
