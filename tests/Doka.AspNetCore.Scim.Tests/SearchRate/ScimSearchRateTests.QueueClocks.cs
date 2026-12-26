namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_WallClockSetForwardDuringTheWait_KeepsTheWaiterUntilItsCreditIsEarned()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiter = await QueueOneWaiterAsync(HourlyQueueOfOne(), cancellationToken);

        // Act
        // WHY: One minute passes the wall-clock deadline of the wait and earns no whole unit of the hourly budget.
        _time.SetWallClock(TimeSpan.FromMinutes(1));
        await _queue.NextExchangeAsync(cancellationToken);
        await _queue.NextExchangeAsync(cancellationToken);
        var stillWaiting = !waiter.IsCompleted;
        _time.SetWallClock(TimeSpan.FromHours(1));
        var reply = await waiter.WaitAsync(cancellationToken);

        // Assert
        Assert.True(stillWaiting);
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_WallClockSetBackDuringTheWait_Returns429WhenTheMaximumWaitHasPassed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiter = await QueueOneWaiterAsync(HourlyQueueOfOne(), cancellationToken);
        _time.SetWallClock(TimeSpan.FromHours(-1));

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));
        var reply = await waiter.WaitAsync(cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_HostWithAClockAheadSearches_LeavesTheWaiterOfTheOtherHostInTheQueue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ahead = new Clock();
        ahead.SetWallClock(TimeSpan.FromMinutes(1));
        var waiter = await QueueOneWaiterAsync(HourlyQueueOfOne(), cancellationToken);
        var other = await StartAsync(
            HourlyQueueOfOne(),
            services => services.AddSingleton<TimeProvider>(ahead),
            cancellationToken);

        // Act
        var reply = await GetAsync(other, Users, "late", cancellationToken);
        await _queue.NextExchangeAsync(cancellationToken);
        await _queue.NextExchangeAsync(cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
        Assert.False(waiter.IsCompleted);
    }

    [Fact]
    public async Task Search_PositionOfAStoppedHostWithinItsMaximumWait_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartWithAnAbandonedPositionAsync(cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_PositionOfAStoppedHostSeenForItsMaximumWait_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartWithAnAbandonedPositionAsync(cancellationToken);
        await GetAsync(host, Users, "a", cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_HostStartedWhileARequestWaits_CountsTheWaiterAgainstTheSharedQueue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiter = await QueueOneWaiterAsync(HourlyQueueOfOne(), cancellationToken);
        var added = await StartAsync(HourlyQueueOfOne(), cancellationToken);

        // Act
        var reply = await GetAsync(added, Users, "late", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
        Assert.False(waiter.IsCompleted);
    }

    [Fact]
    public async Task Search_NewerPolicyChangesTheQueueScopeDuringTheWait_Returns503ForTheWaiterAndFreesItsPosition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiter = await QueueOneWaiterAsync(HourlyQueueOfOne(), cancellationToken);
        var revised = await StartAsync(
            HourlyQueueOfOne() with
            {
                PolicyRevision = 2,
                Instance = "two",
                InstanceQueue = true,
            },
            cancellationToken);

        // Act
        var late = GetAsync(revised, Users, "late", cancellationToken);
        var reply = await waiter.WaitAsync(cancellationToken);

        // WHY: The wait is the check that only the position in the new queue is left; a position of the refused
        // waiter keeps it pending until the test is cancelled.
        await _queue.WaitForAsync(1, cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
        Assert.False(late.IsCompleted);
    }

    [Fact]
    public async Task Search_StorageFailsDuringTheWait_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var modes = new FaultSwitch();
        var host = await StartAsync(HourlyQueueOfOne(), services => ReplaceStore(services, modes), cancellationToken);

        await GetAsync(host, Users, "seed", cancellationToken);
        var waiter = GetAsync(host, Users, "waiter", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);

        // Act
        modes.Fail = true;
        var reply = await waiter.WaitAsync(cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    private static ScimSearchRateOptions HourlyQueueOfOne() => new()
    {
        AllowWaiting = true,
        QueueCapacity = 1,
        MaximumWait = TimeSpan.FromSeconds(1),
        Acquisition = ScimSearchRateAcquisition.InstallationOnly,
        Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1)),
    };

    private async Task<Task<Reply>> QueueOneWaiterAsync(
        ScimSearchRateOptions options,
        CancellationToken cancellationToken
    )
    {
        var host = await StartAsync(options, cancellationToken);
        await GetAsync(host, Users, "seed", cancellationToken);
        var waiter = GetAsync(host, Users, "waiter", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);

        return waiter;
    }

    // WHY: A host that stops without cleaning up leaves its position in the storage. Losing the storage right after
    // the entry leaves exactly that row behind.
    private async Task<HttpClient> StartWithAnAbandonedPositionAsync(
        CancellationToken cancellationToken
    )
    {
        var options = HourlyQueueOfOne() with
        {
            Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromMilliseconds(10)),
        };

        var modes = new FaultSwitch();
        var stopped = await StartAsync(options, services => ReplaceStore(services, modes), cancellationToken);
        await GetAsync(stopped, Users, "seed", cancellationToken);
        modes.AfterExchange = () => modes.Fail = true;
        await GetAsync(stopped, Users, "waiter", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(10));

        return await StartAsync(options, cancellationToken);
    }
}
