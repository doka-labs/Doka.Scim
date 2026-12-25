namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_DiscreteBucketAtItsPeriodBoundary_GrantsTheReplenishmentOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartDrainedDiscreteBucketAsync(cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));

        // Act
        var replies = await SearchAsync(host, 3, cancellationToken);

        // Assert
        // WHY: The third search runs in the same period and must not find a second credit for it.
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests],
            replies
                .Select(reply => reply.Status)
                .ToArray());
    }

    [Fact]
    public async Task Search_DiscreteBucketAfterTwoAndAHalfPeriodsInOneStep_GrantsTwoPeriods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartDrainedDiscreteBucketAsync(cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(2500));

        // Act
        var replies = await SearchAsync(host, 5, cancellationToken);

        // Assert
        Assert.Equal(4, replies.Count(reply => reply.Status == HttpStatusCode.OK));
        AssertRejected(HttpStatusCode.TooManyRequests, replies[^1]);
    }

    [Fact]
    public async Task Search_DiscreteBucketAfterALateRun_KeepsTheRestOfThePeriod()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartDrainedDiscreteBucketAsync(cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(2500));
        await SearchAsync(host, 4, cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(500));

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_DiscreteBucketIdleAtItsFullCapacity_GrantsNoMoreThanTheCapacity()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartDrainedDiscreteBucketAsync(cancellationToken);
        _time.Advance(TimeSpan.FromDays(1));

        // Act
        var replies = await SearchAsync(host, 5, cancellationToken);

        // Assert
        Assert.Equal(4, replies.Count(reply => reply.Status == HttpStatusCode.OK));
        AssertRejected(HttpStatusCode.TooManyRequests, replies[^1]);
    }

    [Fact]
    public async Task Search_ClockSetBackAfterTheBudgetWasSpent_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(TwoPerSecond(ScimSearchRateAlgorithm.TokenBucket), cancellationToken);
        await SearchAsync(host, 2, cancellationToken);
        _time.SetWallClock(TimeSpan.FromMinutes(-1));

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_ClockSetForwardAndBackAgain_GrantsOneCapacityInAdvance()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(TwoPerSecond(ScimSearchRateAlgorithm.TokenBucket), cancellationToken);
        await SearchAsync(host, 2, cancellationToken);
        _time.SetWallClock(TimeSpan.FromMinutes(1));

        // Act
        var ahead = await SearchAsync(host, 3, cancellationToken);
        _time.SetWallClock(TimeSpan.FromMinutes(-1));
        _time.Advance(TimeSpan.FromSeconds(30));
        var afterwards = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(2, ahead.Count(reply => reply.Status == HttpStatusCode.OK));
        AssertRejected(HttpStatusCode.TooManyRequests, afterwards);
    }

    [Fact]
    public async Task Search_TwoHostsWithOffsetClocksTakeTurns_GrantTheCapacityOfTheOffsetOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ahead = new Clock();
        ahead.SetWallClock(TimeSpan.FromMinutes(1));
        var options = TwoPerSecond(ScimSearchRateAlgorithm.TokenBucket);
        var behind = await StartAsync(options, cancellationToken);
        var other = await StartAsync(
            options,
            services => services.AddSingleton<TimeProvider>(ahead),
            cancellationToken);

        await SearchAsync(behind, 2, cancellationToken);

        // Act
        List<Reply> replies = [];
        for (var turn = 0; turn < 3; turn++)
        {
            replies.AddRange(await SearchAsync(other, 2, cancellationToken));
            replies.AddRange(await SearchAsync(behind, 2, cancellationToken));
        }

        // Assert
        Assert.Equal(2, replies.Count(reply => reply.Status == HttpStatusCode.OK));
    }

    private static ScimSearchRateOptions DiscreteBucketOfFour() => new()
    {
        Acquisition = ScimSearchRateAcquisition.ClientOnly,
        Client = new ScimSearchRateBudget(4, 2, TimeSpan.FromSeconds(1))
        {
            Algorithm = ScimSearchRateAlgorithm.DiscreteTokenBucket,
        },
    };

    private async Task<HttpClient> StartDrainedDiscreteBucketAsync(
        CancellationToken cancellationToken
    )
    {
        var host = await StartAsync(DiscreteBucketOfFour(), cancellationToken);
        await SearchAsync(host, 4, cancellationToken);

        return host;
    }

    private static async Task<Reply[]> SearchAsync(
        HttpClient host,
        int requests,
        CancellationToken cancellationToken
    )
    {
        var replies = new Reply[requests];
        for (var index = 0; index < requests; index++)
        {
            replies[index] = await GetAsync(host, Users, "a", cancellationToken);
        }

        return replies;
    }
}
