namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    private const string Heavy = "heavy";
    private const string Light = "light";

    [Fact]
    public async Task Search_QueueOrderNotConfigured_AdmitsTheOldestWaiterFirst()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                AllowWaiting = true,
                Acquisition = ScimSearchRateAcquisition.InstallationOnly,
                Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromMilliseconds(500)),
            },
            cancellationToken);

        await GetAsync(host, Users, "seed", cancellationToken);
        var older = GetAsync(host, Users, "old", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        var younger = GetAsync(host, Users, "new", cancellationToken);
        await _queue.WaitForAsync(2, cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromMilliseconds(500));
        var reply = await older.WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.False(younger.IsCompleted);
    }

    [Fact]
    public async Task Search_FiftyWaitersOfSeveralClientsUnderTheDefaultQueue_Returns429ForTheNextRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(DefaultQueueWithHourlyCredit(), cancellationToken);
        await GetAsync(host, Users, "seed", cancellationToken);
        var waiters = Enumerable
            .Range(0, 50)
            .Select(index => GetAsync(
                host,
                Users,
                "client" + (index % 5).ToString(CultureInfo.InvariantCulture),
                cancellationToken))
            .ToArray();

        await _queue.WaitForAsync(50, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "late", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
        Assert.All(waiters, waiter => Assert.False(waiter.IsCompleted));
    }

    // WHY: The wait before and at the default limit is one sequence over the same waiting request.
    [Fact]
    public async Task Search_MaximumWaitNotConfigured_Returns429AfterOneSecond()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var waiter = await QueueOneWaiterAsync(DefaultQueueWithHourlyCredit(), cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromMilliseconds(999));
        await _queue.NextExchangeAsync(cancellationToken);
        await _queue.NextExchangeAsync(cancellationToken);
        var waitedOn = !waiter.IsCompleted;
        _time.Advance(TimeSpan.FromMilliseconds(1));
        var reply = await waiter.WaitAsync(cancellationToken);

        // Assert
        Assert.True(waitedOn);
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(false, Heavy, Light)]
    [InlineData(true, Light, Heavy)]
    public async Task Search_EarnedCreditFitsOnlyTheWaiterBehindTheHead_IsKeptForTheHeavyHead(
        bool newest,
        string first,
        string second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(WeightedQueueOfTwo(newest), cancellationToken);
        await GetAsync(host, Users, Heavy, cancellationToken);
        var waiters = new Dictionary<string, Task<Reply>>(StringComparer.Ordinal)
        {
            [first] = GetAsync(host, Users, first, cancellationToken),
        };

        await _queue.WaitForAsync(1, cancellationToken);
        waiters[second] = GetAsync(host, Users, second, cancellationToken);
        await _queue.WaitForAsync(2, cancellationToken);

        // Act
        // WHY: The first second earns the one unit the light waiter needs. The heavy head gets its two units after
        // the second one only when nobody took the first.
        _time.Advance(TimeSpan.FromSeconds(1));
        for (var look = 0; look < 4; look++)
        {
            await _queue.NextExchangeAsync(cancellationToken);
        }

        _time.Advance(TimeSpan.FromSeconds(1));
        var reply = await waiters[Heavy]
            .WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.False(waiters[Light].IsCompleted);
    }

    [Fact]
    public async Task Search_WaitersOfWeightTwoUnderBothBudgets_TakeOnePositionEach()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(
            WeightedQueueOfTwo(false) with
            {
                Acquisition = ScimSearchRateAcquisition.Atomic,
                Client = new ScimSearchRateBudget(2, 1, TimeSpan.FromSeconds(1)),
                Weight = (_, _) => 2,
            },
            cancellationToken);

        await GetAsync(host, Users, "a", cancellationToken);
        var first = GetAsync(host, Users, "a", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        var second = GetAsync(host, Users, "b", cancellationToken);
        await _queue.WaitForAsync(2, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "c", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
    }

    [Fact]
    public async Task Search_CreditEarnedWhileAnOlderPositionWaits_KeepsTheNewcomerBehindIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartBehindAnEarnedPositionAsync(false, cancellationToken);

        // Act
        var newcomer = GetAsync(host, Users, "late", cancellationToken);
        await _queue.WaitForAsync(2, cancellationToken);

        // Assert
        Assert.False(newcomer.IsCompleted);
    }

    [Fact]
    public async Task Search_CreditEarnedWhileAnOlderPositionWaitsUnderNewestFirst_AdmitsTheNewcomer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartBehindAnEarnedPositionAsync(true, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "late", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_WaiterOnEachOfTwoInstancesWithInstanceBudgets_AdmitsBothFromTheirOwnBudgets()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var one = await StartAsync(InstanceBudgetWithQueue("one"), cancellationToken);
        var two = await StartAsync(InstanceBudgetWithQueue("two"), cancellationToken);
        await GetAsync(one, Users, "a", cancellationToken);
        await GetAsync(two, Users, "a", cancellationToken);
        var first = GetAsync(one, Users, "a", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        var second = GetAsync(two, Users, "a", cancellationToken);
        await _queue.WaitForAsync(2, cancellationToken);

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));
        var replies = await Task
            .WhenAll(first, second)
            .WaitAsync(cancellationToken);

        // Assert
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.OK, reply.Status));
    }

    [Fact]
    public async Task Search_WaiterExpiredUnderAtomicAcquisition_LeavesItsClientBudgetUncharged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(QueueUnderBothBudgets(ScimSearchRateAcquisition.Atomic, 1), cancellationToken);
        await GetAsync(host, Users, "other", cancellationToken);
        var waiter = GetAsync(host, Users, "a", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(4));
        await waiter.WaitAsync(cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_WaiterExpiredUnderClientFirstAcquisition_KeepsItsClientBudgetCharged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(QueueUnderBothBudgets(ScimSearchRateAcquisition.ClientFirst, 1), cancellationToken);
        await GetAsync(host, Users, "other", cancellationToken);
        var waiter = GetAsync(host, Users, "a", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(4));
        await waiter.WaitAsync(cancellationToken);

        // Act
        var next = GetAsync(host, Users, "a", cancellationToken);
        await Task.WhenAny(next, _queue.WaitForAsync(1, cancellationToken));

        // Assert
        // WHY: The installation budget has refilled, so only the kept client charge makes the next search wait.
        Assert.False(next.IsCompleted);
    }

    [Fact]
    public async Task Search_WaiterAdmittedUnderClientFirstAcquisition_IsChargedOnceByItsClientBudget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(QueueUnderBothBudgets(ScimSearchRateAcquisition.ClientFirst, 2), cancellationToken);
        await GetAsync(host, Users, "other", cancellationToken);
        var waiter = GetAsync(host, Users, "a", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));
        await waiter.WaitAsync(cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_CursorExpiresWhileItsRequestWaits_Returns400ExpiredCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                AllowWaiting = true,
                MaximumWait = TimeSpan.FromHours(1),
                Acquisition = ScimSearchRateAcquisition.InstallationOnly,
                Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromMinutes(20)),
            },
            cancellationToken);

        var cursor = await FirstCursorAsync(host, "a", cancellationToken);
        var waiter = GetAsync(host, "Users?count=1&cursor=" + cursor, "a", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);

        // Act
        // WHY: The cursor and the credit follow the wall clock. Moving only that clock keeps the time limit of the
        // whole operation out of the test.
        _time.SetWallClock(TimeSpan.FromMinutes(20));
        var reply = await waiter.WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.NotNull(reply.Error);
        Assert.Equal("expiredCursor", (string?)reply.Error["scimType"]);
    }

    private static ScimSearchRateOptions DefaultQueueWithHourlyCredit() => new()
    {
        AllowWaiting = true,
        Acquisition = ScimSearchRateAcquisition.InstallationOnly,
        Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1)),
    };

    private static ScimSearchRateOptions WeightedQueueOfTwo(
        bool newest
    ) => SharedQueueOfTwo(newest) with
    {
        Aggregate = new ScimSearchRateBudget(2, 1, TimeSpan.FromSeconds(1)),
        MaximumWeight = 2,
        Weight = (_, scope) => scope.ActorId == Heavy
            ? 2
            : 1,
    };

    private static ScimSearchRateOptions InstanceBudgetWithQueue(
        string instance
    ) => InstanceBudget(instance) with
    {
        AllowWaiting = true,
        QueueCapacity = 1,
        MaximumWait = TimeSpan.FromSeconds(4),
    };

    private static ScimSearchRateOptions QueueUnderBothBudgets(
        ScimSearchRateAcquisition acquisition,
        int clientUnits
    ) => new()
    {
        AllowWaiting = true,
        MaximumWait = TimeSpan.FromSeconds(4),
        Acquisition = acquisition,
        Client = new ScimSearchRateBudget(clientUnits, 1, TimeSpan.FromDays(1)),
        Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)),
    };

    private async Task<HttpClient> StartBehindAnEarnedPositionAsync(
        bool newest,
        CancellationToken cancellationToken
    )
    {
        // WHY: The older position belongs to a host that no longer looks at the queue. The earned unit therefore
        // stays untouched until the newcomer arrives.
        var modes = new FaultSwitch();
        var stopped = await StartAsync(
            SharedQueueOfTwo(newest),
            services => ReplaceStore(services, modes),
            cancellationToken);

        await GetAsync(stopped, Users, "seed", cancellationToken);
        modes.AfterExchange = () => modes.Fail = true;
        await GetAsync(stopped, Users, "waiter", cancellationToken);
        await _queue.WaitForAsync(1, cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));

        return await StartAsync(SharedQueueOfTwo(newest), cancellationToken);
    }

    private static async Task<string> FirstCursorAsync(
        HttpClient host,
        string actor,
        CancellationToken cancellationToken
    )
    {
        foreach (var name in new[] { "first", "second" })
        {
            var created = await PostAsync(
                host,
                "Users",
                actor,
                $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{name}}"}""",
                cancellationToken);

            Assert.Equal(HttpStatusCode.Created, created.Status);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("Users?count=1&cursor", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
        using var response = await host.SendAsync(request, cancellationToken);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(body);

        return Uri.EscapeDataString(Assert.IsType<string>((string?)body["nextCursor"]));
    }
}
