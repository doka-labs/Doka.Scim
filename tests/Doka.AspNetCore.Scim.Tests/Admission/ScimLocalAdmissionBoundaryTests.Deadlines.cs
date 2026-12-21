using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimLocalAdmissionBoundaryTests
{
    [Theory]
    [InlineData(null, 1000)]
    [InlineData(250, 250)]
    [InlineData(5000, 5000)]
    public async Task EnterAsync_CallerQueued_ArmsOneTimerForTheMaximumWait(
        int? milliseconds,
        int armed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var admission = CreateWaiting(1, null, milliseconds, clock);
        await using var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var waiting = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // Assert
        Assert.False(waiting.IsCompleted);
        Assert.Equal([TimeSpan.FromMilliseconds(armed)], clock.DueTimes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(250)]
    [InlineData(5000)]
    public async Task Dispose_PermitReturnedOneTickBeforeTheDeadline_AdmitsTheWaiter(
        int? milliseconds
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var admission = CreateWaiting(1, null, milliseconds, clock);
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        clock.Elapsed = s_queueEntry;
        var waiting = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapsed = s_queueEntry + TimeSpan.FromMilliseconds(milliseconds ?? 1000) - TimeSpan.FromTicks(1);

        // Act
        owner.Dispose();
        await using var granted = await waiting;
        var surplus = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.NotNull(granted);
        Assert.Null(surplus);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(250)]
    [InlineData(5000)]
    public async Task Dispose_PermitReturnedExactlyAtTheDeadline_RejectsTheWaiter503AndKeepsThePermitFree(
        int? milliseconds
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var admission = CreateWaiting(1, null, milliseconds, clock);
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        clock.Elapsed = s_queueEntry;
        var waiting = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapsed = s_queueEntry + TimeSpan.FromMilliseconds(milliseconds ?? 1000);

        // Act
        owner.Dispose();
        var error = await Record.ExceptionAsync(() => waiting);
        await using var free = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.NotNull(free);
    }

    [Fact]
    public async Task EnterAsync_QueueFullAndOldestWaiterOneTickBeforeItsDeadline_RejectsTheNewcomer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var admission = CreateWaiting(1, 1, null, clock);
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        clock.Elapsed = s_queueEntry;
        var oldest = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapsed = s_queueEntry + TimeSpan.FromSeconds(1) - TimeSpan.FromTicks(1);

        // Act
        var rejection = await RecordRejectionAsync(admission, cancellationToken);

        owner.Dispose();
        await using var granted = await oldest;

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(rejection);
        Assert.Equal(503, failure.Status);
        Assert.Equal(Occupied, failure.Message);
        Assert.NotNull(granted);
    }

    [Fact]
    public async Task EnterAsync_QueueFullAndOldestWaiterExactlyAtItsDeadline_ReplacesItWithTheNewcomer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var admission = CreateWaiting(1, 1, null, clock);
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        clock.Elapsed = s_queueEntry;
        var oldest = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapsed = s_queueEntry + TimeSpan.FromSeconds(1);

        // Act
        var newcomer = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // WHY: The permit is returned first, so that the oldest waiter is settled either way and a defect cannot
        // leave the test waiting for it.
        owner.Dispose();
        await using var granted = await newcomer;
        var error = await Record.ExceptionAsync(() => oldest);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.NotNull(granted);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(uint.MaxValue * TimeSpan.TicksPerMillisecond)]
    public void Constructor_MaximumWaitOutsideTheTimerRange_ThrowsForTheOptions(
        long ticks
    )
    {
        // Arrange
        var options = new ScimAdmissionOptions
        {
            AllowWaiting = true,
            MaximumWait = TimeSpan.FromTicks(ticks),
        };

        // Act
        var error = Record.Exception(() => new ScimLocalAdmission(options, TimeProvider.System));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("options", failure.ParamName);
    }

    [Theory]
    [InlineData(1)]
    [InlineData((uint.MaxValue - 1) * TimeSpan.TicksPerMillisecond)]
    public async Task Constructor_MaximumWaitAtAnEndOfTheTimerRange_ArmsThatWait(
        long ticks
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var options = new ScimAdmissionOptions
        {
            Capacity = 1,
            AllowWaiting = true,
            MaximumWait = TimeSpan.FromTicks(ticks),
        };

        // Act
        var admission = new ScimLocalAdmission(options, clock);
        await using var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var waiting = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // Assert
        Assert.False(waiting.IsCompleted);
        Assert.Equal([TimeSpan.FromTicks(ticks)], clock.DueTimes);
    }
}
