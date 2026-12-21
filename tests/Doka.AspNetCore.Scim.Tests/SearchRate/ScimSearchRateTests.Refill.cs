using System.Globalization;
using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Search_SlidingWindowChargeFitsTheLiveSegments_Returns200(
        int precedingSteps
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SlidingWindowOfFourSegments(), cancellationToken);
        await ReplaySegmentStepsAsync(host, precedingSteps, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_SlidingWindowStillHoldsTheChargesOfTheLaterSegments_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SlidingWindowOfFourSegments(), cancellationToken);
        await ReplaySegmentStepsAsync(host, 3, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Search_BucketStartedEmptyWithoutAWholeEarnedUnit_Returns429(
        int precedingSteps
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(EmptyBucketOfOneUnitPerSecond(), cancellationToken);
        await ReplayEmptyBucketStepsAsync(host, precedingSteps, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Search_BucketStartedEmptyAfterEarningAUnit_Returns200(
        int precedingSteps
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(EmptyBucketOfOneUnitPerSecond(), cancellationToken);
        await ReplayEmptyBucketStepsAsync(host, precedingSteps, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_OneHundredRequestsOfTenClientsUnderTheDefaultAggregate_Return200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(new ScimSearchRateOptions(), cancellationToken);

        // Act
        var replies = await SpendDefaultAggregateAsync(host, cancellationToken);

        // Assert
        Assert.Equal(100, replies.Count);
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.OK, reply.Status));
    }

    [Theory]
    [InlineData(0, "Groups?count=0")]
    [InlineData(1, "Users?count=0")]
    [InlineData(3, "Users?count=0")]
    public async Task Search_NewClientWhileTheDefaultAggregateHasNoWholeUnit_Returns429(
        int precedingSteps,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(new ScimSearchRateOptions(), cancellationToken);
        await SpendDefaultAggregateAsync(host, cancellationToken);
        await ReplayDefaultAggregateStepsAsync(host, precedingSteps, cancellationToken);

        // Act
        var reply = await GetAsync(host, path, "new", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_NewClientTwentyMillisecondsAfterTheDefaultAggregateWasSpent_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(new ScimSearchRateOptions(), cancellationToken);
        await SpendDefaultAggregateAsync(host, cancellationToken);
        await ReplayDefaultAggregateStepsAsync(host, 2, cancellationToken);

        // Act
        var reply = await GetAsync(host, Groups, "new", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    private static ScimSearchRateOptions SlidingWindowOfFourSegments() => new()
    {
        Acquisition = ScimSearchRateAcquisition.ClientOnly,
        Client = new ScimSearchRateBudget(2, 1, TimeSpan.FromSeconds(1))
        {
            Algorithm = ScimSearchRateAlgorithm.SlidingWindow,
            Segments = 4,
        },
    };

    private static ScimSearchRateOptions EmptyBucketOfOneUnitPerSecond() => new()
    {
        Acquisition = ScimSearchRateAcquisition.ClientOnly,
        Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)) { InitialCredit = 0 },
    };

    // WHY: The steps are the requests of one sliding-window journey in their original order: request, +800 ms
    // request, +200 ms request, request, +750 ms request. The helper replays the leading requests and the clock
    // advance that precedes the next one.
    private async Task ReplaySegmentStepsAsync(
        HttpClient host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        int[] advances = [0, 800, 200, 0, 750];
        for (var step = 0; step < steps; step++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(advances[step]));
            await GetAsync(host, Users, "a", cancellationToken);
        }

        _time.Advance(TimeSpan.FromMilliseconds(advances[steps]));
    }

    // WHY: The steps are one empty-bucket journey in its original order: request, +400 ms request, +600 ms request,
    // +10 days request; the clock advance that precedes the next request belongs to the replayed step.
    private async Task ReplayEmptyBucketStepsAsync(
        HttpClient host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        TimeSpan[] advances =
        [
            TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(600), TimeSpan.FromDays(10), TimeSpan.Zero,
        ];

        foreach (var advance in advances.Take(steps))
        {
            await GetAsync(host, Users, "a", cancellationToken);
            _time.Advance(advance);
        }
    }

    private static async Task<List<Reply>> SpendDefaultAggregateAsync(
        HttpClient host,
        CancellationToken cancellationToken
    )
    {
        List<Reply> replies = [];
        for (var i = 0; i < 100; i++)
        {
            var actor = "client" + (i % 10).ToString(CultureInfo.InvariantCulture);
            replies.Add(await GetAsync(host, Users, actor, cancellationToken));
        }

        return replies;
    }

    // WHY: The steps continue the default-aggregate journey in its original order: Groups request, +19 ms Users
    // request, +1 ms Groups request; the clock advance that precedes the next request belongs to the replayed step.
    private async Task ReplayDefaultAggregateStepsAsync(
        HttpClient host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        (string Path, int Advance)[] journey = [(Groups, 19), (Users, 1), (Groups, 0)];
        foreach (var (path, advance) in journey.Take(steps))
        {
            await GetAsync(host, path, "new", cancellationToken);
            _time.Advance(TimeSpan.FromMilliseconds(advance));
        }
    }
}
