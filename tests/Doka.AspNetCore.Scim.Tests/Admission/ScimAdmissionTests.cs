using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed class ScimAdmissionTests
{
    // WHY: Only the clock of a case ends a wait in the queue, whatever the machine does.
    private static readonly TimeSpan s_queueWait = TimeSpan.FromDays(1);

    [Fact]
    public async Task TryEnterAsync_LeaseHolderTokenCancelled_ReturnsNoLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 1 }, TimeProvider.System);
        using var request = new CancellationTokenSource();
        await using var occupied = await admission.EnterAsync(ScimAdmissionUse.Request, request.Token);
        await request.CancelAsync();

        // Act
        var lease = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Null(lease);
    }

    [Fact]
    public async Task EnterAsync_LeaseHolderTokenCancelled_Rejects503WithoutScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 1 }, TimeProvider.System);
        using var request = new CancellationTokenSource();
        await using var occupied = await admission.EnterAsync(ScimAdmissionUse.Request, request.Token);
        await request.CancelAsync();

        // Act
        var error = await Record.ExceptionAsync(async ()
            => await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
    }

    [Fact]
    public async Task Dispose_LeaseDisposedTwice_ReleasesCapacityOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 1 }, TimeProvider.System);
        using var request = new CancellationTokenSource();
        var occupied = await admission.EnterAsync(ScimAdmissionUse.Request, request.Token);
        await request.CancelAsync();

        // Act
        occupied.Dispose();
        occupied.Dispose();
        await using var replacement = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var surplus = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.NotNull(replacement);
        Assert.Null(surplus);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnterAsync_QueueFull_Rejects503(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = CreateWaitingAdmission(newest, new QueueClock());
        await using var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        _ = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        _ = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // Act
        var rejectedError = await Record.ExceptionAsync(async ()
            => await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(rejectedError);
        Assert.Equal(503, rejected.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Dispose_NewcomerRejectedByFullQueue_ServesExistingWaitersInConfiguredOrder(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = CreateWaitingAdmission(newest, new QueueClock());
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var older = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        var younger = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        _ = await Record.ExceptionAsync(async ()
            => await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        var servedFirst = newest
            ? younger
            : older;

        var servedLast = newest
            ? older
            : younger;

        // Act
        owner.Dispose();
        bool lastServedWhileFirstHeld;
        await using (await servedFirst)
        {
            lastServedWhileFirstHeld = servedLast.IsCompleted;
        }

        await using var remaining = await servedLast;
        var surplus = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.False(lastServedWhileFirstHeld);
        Assert.Null(surplus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_NextWaiterCancelledBeforeItsCallbackRan_HandsLeaseToFollowingWaiter(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = CreateWaitingAdmission(newest, new QueueClock());
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        using var request = new CancellationTokenSource();
        var first = admission
            .EnterAsync(
                ScimAdmissionUse.Request,
                newest
                    ? cancellationToken
                    : request.Token)
            .AsTask();

        var last = admission
            .EnterAsync(
                ScimAdmissionUse.Request,
                newest
                    ? request.Token
                    : cancellationToken)
            .AsTask();

        var cancelled = newest
            ? last
            : first;

        var next = newest
            ? first
            : last;

        // WHY: Callbacks run in reverse registration order, so the lease is released before the queue's own
        // cancellation callback removes the cancelled waiter.
        await using var releaseBeforeQueueCallback = request.Token.Register(owner.Dispose);

        // Act
        await request.CancelAsync();
        var error = await Record.ExceptionAsync(() => cancelled);
        await using var granted = await next;
        var surplus = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var failure = Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(request.Token, failure.CancellationToken);
        Assert.Null(surplus);
    }

    [Fact]
    public async Task Dispose_WaiterDeadlinePassedBeforeTimerCallback_RejectsExpiredWaiterAndServesNext()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new QueueClock();
        var admission = CreateWaitingAdmission(false, clock);
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var expired = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapse(s_queueWait);
        var next = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // Act
        owner.Dispose();
        var error = await Record.ExceptionAsync(() => expired);
        await using var granted = await next;
        var surplus = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, failure.Status);
        Assert.Null(surplus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnterAsync_QueueFullWithExpiredWaiter_ReplacesExpiredWaiterWithNewcomer(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new QueueClock();
        var admission = CreateWaitingAdmission(newest, clock);
        await using var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var expired = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapse(s_queueWait / 2);
        var existing = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapse(s_queueWait);

        // Act
        var incoming = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        var timeoutError = await Record.ExceptionAsync(() => expired);

        // Assert
        var timeout = Assert.IsType<ScimProtocolException>(timeoutError);
        Assert.Equal(503, timeout.Status);
        Assert.False(existing.IsCompleted);
        Assert.False(incoming.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnterAsync_QueueRefilledAfterExpiredWaiterReplaced_Rejects503(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new QueueClock();
        var admission = CreateWaitingAdmission(newest, clock);
        await using var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var expired = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapse(s_queueWait / 2);
        _ = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapse(s_queueWait);
        _ = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        _ = await Record.ExceptionAsync(() => expired);

        // Act
        var overflowError = await Record.ExceptionAsync(async ()
            => await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        // Assert
        var overflow = Assert.IsType<ScimProtocolException>(overflowError);
        Assert.Equal(503, overflow.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_ExpiredWaiterReplacedInFullQueue_ServesRemainingWaitersInConfiguredOrder(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new QueueClock();
        var admission = CreateWaitingAdmission(newest, clock);
        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var expired = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapse(s_queueWait / 2);
        var existing = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        clock.Elapse(s_queueWait);
        var incoming = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        _ = await Record.ExceptionAsync(() => expired);
        _ = await Record.ExceptionAsync(async ()
            => await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        var servedFirst = newest
            ? incoming
            : existing;

        var servedLast = newest
            ? existing
            : incoming;

        // Act
        owner.Dispose();
        bool lastServedWhileFirstHeld;
        await using (await servedFirst)
        {
            lastServedWhileFirstHeld = servedLast.IsCompleted;
        }

        await using var last = await servedLast;
        var surplus = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.False(lastServedWhileFirstHeld);
        Assert.Null(surplus);
    }

    [Fact]
    public async Task EnterAsync_TimerCreationFails_ThrowsAndLeavesNoWaiterBehind()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
            },
            new UnavailableTimerClock());

        var owner = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async ()
            => await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        owner.Dispose();
        await using var replacement = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(error);
        Assert.Equal("Timer unavailable.", failure.Message);
        Assert.NotNull(replacement);
    }

    [Fact]
    public async Task EnterAsync_WaitingCallerCancels_ThrowsOperationCanceledWithCallerToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = CreateShortWaitAdmission(new ControlledTimerClock());
        await using var active = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        using var source = new CancellationTokenSource();
        var waiting = admission
            .EnterAsync(ScimAdmissionUse.Request, source.Token)
            .AsTask();

        // Act
        await source.CancelAsync();
        var error = await Record.ExceptionAsync(() => waiting);

        // Assert
        var failure = Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(source.Token, failure.CancellationToken);
    }

    [Fact]
    public async Task EnterAsync_MaximumWaitElapses_Rejects503WithoutGrantingLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ControlledTimerClock();
        var admission = CreateShortWaitAdmission(clock);
        await using var active = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var timed = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // Act
        var fired = Assert
            .IsType<ITimer>(clock.Armed, exactMatch: false)
            .Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);

        var timeoutError = await Record.ExceptionAsync(() => timed);
        var surplus = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var timeout = Assert.IsType<ScimProtocolException>(timeoutError);
        Assert.True(fired);
        Assert.Equal(503, timeout.Status);
        Assert.Null(surplus);
    }

    private static ScimLocalAdmission CreateWaitingAdmission(
        bool newest,
        TimeProvider clock
    ) => new(
        new ScimAdmissionOptions
        {
            Capacity = 1,
            QueueCapacity = 2,
            AllowWaiting = true,
            NewestFirst = newest,
            MaximumWait = s_queueWait,
        },
        clock);

    private static ScimLocalAdmission CreateShortWaitAdmission(
        TimeProvider clock
    ) => new(
        new ScimAdmissionOptions
        {
            Capacity = 1,
            AllowWaiting = true,
            MaximumWait = TimeSpan.FromMilliseconds(20),
        },
        clock);

    private sealed class UnavailableTimerClock : TimeProvider
    {
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        ) => throw new InvalidOperationException("Timer unavailable.");
    }

    private sealed class QueueClock : TimeProvider
    {
        private long _timestamp;

        internal void Elapse(
            TimeSpan total
        ) => _timestamp = (long)(total.TotalSeconds * TimestampFrequency);

        public override long GetTimestamp() => _timestamp;
    }

    private sealed class ControlledTimerClock : TimeProvider
    {
        internal ITimer? Armed { get; private set; }

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            if (dueTime != TimeSpan.FromMilliseconds(20)
                || period != Timeout.InfiniteTimeSpan)
            {
                throw new InvalidOperationException("The admission armed its wait timer with an unexpected schedule.");
            }

            return Armed = base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }
}
