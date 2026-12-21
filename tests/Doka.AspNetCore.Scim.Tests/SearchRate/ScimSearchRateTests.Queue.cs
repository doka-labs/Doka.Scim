using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_FirstRequestUnderASharedWaitingPolicy_Returns200(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = await StartAsync(SharedQueueOfTwo(newest), cancellationToken);

        // Act
        var reply = await GetAsync(first, Users, "seed", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_SharedQueueAlreadyHoldsItsTwoWaiters_Returns429WithoutDisplacingAWaiter(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiters = await QueueTwoWaitersAsync(newest, cancellationToken);

        // Act
        var reply = await GetAsync(waiters.Second, Users, "late", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
        Assert.False(waiters.Older.IsCompleted);
        Assert.False(waiters.Younger.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_OneUnitEarnedWhileTwoRequestsWait_AdmitsOnlyTheWaiterInTheConfiguredOrder(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiters = await QueueTwoWaitersAsync(newest, cancellationToken);
        await GetAsync(waiters.Second, Users, "late", cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));
        var preferred = await waiters
            .Preferred(newest)
            .WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, preferred.Status);
        Assert.False(
            waiters.Other(newest)
                .IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_SecondUnitEarnedWhileOneRequestStillWaits_AdmitsTheRemainingWaiterAndEmptiesTheQueue(
        bool newest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiters = await QueueTwoWaitersAsync(newest, cancellationToken);
        await GetAsync(waiters.Second, Users, "late", cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));
        await waiters
            .Preferred(newest)
            .WaitAsync(cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));
        var remaining = await waiters
            .Other(newest)
            .WaitAsync(cancellationToken);

        // WHY: The wait is the check that the queue drains; a waiter left behind keeps it pending until the test
        // is cancelled.
        await _queue.WaitForAsync(0, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, remaining.Status);
    }

    [Fact]
    public async Task Search_FirstRequestUnderAOneSecondWaitingPolicy_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(QueueOfOneForOneSecond(), cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_WaiterReachesItsMaximumWait_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(QueueOfOneForOneSecond(), cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        var expired = GetAsync(client, Users, "b", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));
        var reply = await expired.WaitAsync(cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_AfterAWaiterExpiredAtTheRefillInstant_Returns200ForTheNextRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(QueueOfOneForOneSecond(), cancellationToken);
        await ExpireOneWaiterAsync(client, cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_WaiterLosesItsAuthorization_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(QueueOfOneForOneSecond(), cancellationToken);
        await ExpireOneWaiterAsync(client, cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        var forbidden = GetAsync(client, Users, "b", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);

        // Act
        _access.Revoked.TryAdd("b", true);
        var reply = await forbidden.WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Fact]
    public async Task Search_WaitingCallerCancels_ThrowsOperationCanceledAndReleasesItsQueueSlot()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(QueueOfOneForOneSecond(), cancellationToken);
        await ExpireOneWaiterAsync(client, cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        var forbidden = GetAsync(client, Users, "b", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        _access.Revoked.TryAdd("b", true);
        await forbidden.WaitAsync(cancellationToken);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var dropped = GetAsync(client, Users, "c", cancel.Token);
        await _queue.WaitForAsync(1, cancellationToken);

        // Act
        await cancel.CancelAsync();
        var error = await Record.ExceptionAsync(() => dropped);

        // WHY: The wait is the check that the cancelled waiter leaves the queue; a slot left behind keeps it pending
        // until the test is cancelled.
        await _queue.WaitForAsync(0, cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
    }

    [Fact]
    public async Task Search_FirstRequestUnderAPerInstanceWaitingPolicy_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = await StartAsync(InstanceQueueOfOne("one"), cancellationToken);

        // Act
        var reply = await GetAsync(first, Users, "seed", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_QueueOfTheOwnInstanceIsFull_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiters = await QueueOneWaiterPerInstanceAsync(cancellationToken);

        // Act
        var reply = await GetAsync(waiters.Second, Users, "third", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_OneSharedUnitEarnedWhileEachInstanceHoldsAWaiter_AdmitsExactlyOneOfThem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiters = await QueueOneWaiterPerInstanceAsync(cancellationToken);
        await GetAsync(waiters.Second, Users, "third", cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));
        var admitted = await await Task
            .WhenAny(waiters.Older, waiters.Younger)
            .WaitAsync(cancellationToken);

        // WHY: The wait is the check that exactly one waiter remains queued across both instances.
        await _queue.WaitForAsync(1, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, admitted.Status);
    }

    [Fact]
    public async Task Search_SecondSharedUnitEarnedWhileOneInstanceStillHoldsAWaiter_AdmitsBothWaiters()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiters = await QueueOneWaiterPerInstanceAsync(cancellationToken);
        await GetAsync(waiters.Second, Users, "third", cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));
        await Task
            .WhenAny(waiters.Older, waiters.Younger)
            .WaitAsync(cancellationToken);

        await _queue.WaitForAsync(1, cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));
        var replies = await Task
            .WhenAll(waiters.Older, waiters.Younger)
            .WaitAsync(cancellationToken);

        // Assert
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.OK, reply.Status));
    }

    private static ScimSearchRateOptions SharedQueueOfTwo(
        bool newest
    ) => new()
    {
        AllowWaiting = true,
        QueueCapacity = 2,
        MaximumWait = TimeSpan.FromSeconds(4),
        NewestFirst = newest,
        Acquisition = ScimSearchRateAcquisition.InstallationOnly,
        Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)),
    };

    private static ScimSearchRateOptions QueueOfOneForOneSecond() => new()
    {
        AllowWaiting = true,
        QueueCapacity = 1,
        MaximumWait = TimeSpan.FromSeconds(1),
        Acquisition = ScimSearchRateAcquisition.InstallationOnly,
        Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)),
    };

    private static ScimSearchRateOptions InstanceQueueOfOne(
        string instance
    ) => new()
    {
        Instance = instance,
        InstanceQueue = true,
        AllowWaiting = true,
        QueueCapacity = 1,
        MaximumWait = TimeSpan.FromSeconds(4),
        Acquisition = ScimSearchRateAcquisition.InstallationOnly,
        Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)),
    };

    private async Task<Waiters> QueueTwoWaitersAsync(
        bool newest,
        CancellationToken cancellationToken
    )
    {
        var config = SharedQueueOfTwo(newest);
        var first = await StartAsync(config, cancellationToken);
        var second = await StartAsync(config, cancellationToken);
        await GetAsync(first, Users, "seed", cancellationToken);
        var older = GetAsync(first, Users, "old", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        var younger = GetAsync(second, Groups, "new", cancellationToken);
        await _queue.WaitForAsync(2, cancellationToken);

        return new Waiters(second, older, younger);
    }

    private async Task<Waiters> QueueOneWaiterPerInstanceAsync(
        CancellationToken cancellationToken
    )
    {
        var first = await StartAsync(InstanceQueueOfOne("one"), cancellationToken);
        var second = await StartAsync(InstanceQueueOfOne("two"), cancellationToken);
        await GetAsync(first, Users, "seed", cancellationToken);
        var a = GetAsync(first, Users, "a", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        var b = GetAsync(second, Groups, "b", cancellationToken);
        await _queue.WaitForAsync(2, cancellationToken);

        return new Waiters(second, a, b);
    }

    private async Task ExpireOneWaiterAsync(
        HttpClient client,
        CancellationToken cancellationToken
    )
    {
        await GetAsync(client, Users, "a", cancellationToken);
        var expired = GetAsync(client, Users, "b", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));
        await expired.WaitAsync(cancellationToken);
    }

    private sealed record Waiters(
        HttpClient Second,
        Task<Reply> Older,
        Task<Reply> Younger
    )
    {
        internal Task<Reply> Preferred(
            bool newest
        ) => newest
            ? Younger
            : Older;

        internal Task<Reply> Other(
            bool newest
        ) => newest
            ? Older
            : Younger;
    }
}
