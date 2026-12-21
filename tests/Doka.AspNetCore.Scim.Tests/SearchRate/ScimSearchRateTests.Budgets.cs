using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_FourteenRequestsOfOneClientAcrossTwoHostsAndCredentials_AdmitsTheBurstOfTen()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimSearchRateOptions();
        var first = await StartAsync(options, cancellationToken);
        var second = await StartAsync(options, cancellationToken);

        // Act
        var responses = await SendDefaultBurstAsync(first, second, cancellationToken);

        // Assert
        Assert.Equal(10, responses.Count(reply => reply.Status == HttpStatusCode.OK));
        var rejected = responses
            .Where(reply => reply.Status != HttpStatusCode.OK)
            .ToArray();

        Assert.Equal(4, rejected.Length);
        Assert.All(rejected, reply => AssertRejected(HttpStatusCode.TooManyRequests, reply));
    }

    [Fact]
    public async Task Search_OtherClientAfterAnotherClientExhaustedItsBurst_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimSearchRateOptions();
        var first = await StartAsync(options, cancellationToken);
        var second = await StartAsync(options, cancellationToken);
        await SendDefaultBurstAsync(first, second, cancellationToken);

        // Act
        var reply = await GetAsync(second, "?count=0", "other", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_ExhaustedClientOneMillisecondBeforeTheNextCredit_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimSearchRateOptions();
        var first = await StartAsync(options, cancellationToken);
        var second = await StartAsync(options, cancellationToken);
        await SendDefaultBurstAsync(first, second, cancellationToken);
        await GetAsync(second, "?count=0", "other", cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(199));

        // Act
        var reply = await GetAsync(second, Users, "client/rotated", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_ExhaustedClientWhenTheNextCreditIsEarned_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimSearchRateOptions();
        var first = await StartAsync(options, cancellationToken);
        var second = await StartAsync(options, cancellationToken);
        await SendDefaultBurstAsync(first, second, cancellationToken);
        await GetAsync(second, "?count=0", "other", cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(199));
        await GetAsync(second, Users, "client/rotated", cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(1));

        // Act
        var reply = await GetAsync(first, Users, "client/first", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_RotatedCredentialAfterTheEarnedCreditWasSpent_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimSearchRateOptions();
        var first = await StartAsync(options, cancellationToken);
        var second = await StartAsync(options, cancellationToken);
        await SendDefaultBurstAsync(first, second, cancellationToken);
        await GetAsync(second, "?count=0", "other", cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(199));
        await GetAsync(second, Users, "client/rotated", cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(1));
        await GetAsync(first, Users, "client/first", cancellationToken);

        // Act
        var reply = await GetAsync(second, Groups, "client/rotated", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(ScimSearchRateAlgorithm.TokenBucket)]
    [InlineData(ScimSearchRateAlgorithm.DiscreteTokenBucket)]
    [InlineData(ScimSearchRateAlgorithm.FixedWindow)]
    [InlineData(ScimSearchRateAlgorithm.SlidingWindow)]
    public async Task Search_RequestsWithinTheClientBudget_Return200(
        ScimSearchRateAlgorithm algorithm
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(TwoPerSecond(algorithm), cancellationToken);

        // Act
        Reply[] replies =
        [
            await GetAsync(client, Users, "a", cancellationToken),
            await GetAsync(client, Users, "a", cancellationToken),
        ];

        // Assert
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.OK, reply.Status));
    }

    [Theory]
    [InlineData(ScimSearchRateAlgorithm.TokenBucket)]
    [InlineData(ScimSearchRateAlgorithm.DiscreteTokenBucket)]
    [InlineData(ScimSearchRateAlgorithm.FixedWindow)]
    [InlineData(ScimSearchRateAlgorithm.SlidingWindow)]
    public async Task Search_RequestBeyondTheClientBudget_Returns429(
        ScimSearchRateAlgorithm algorithm
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(TwoPerSecond(algorithm), cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);

        // Act
        var reply = await GetAsync(client, Groups, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(ScimSearchRateAlgorithm.TokenBucket, 500)]
    [InlineData(ScimSearchRateAlgorithm.FixedWindow, 1000)]
    [InlineData(ScimSearchRateAlgorithm.SlidingWindow, 1000)]
    public async Task Search_ExhaustedBudgetAtTheTimeBoundaryOfItsAlgorithm_Returns200(
        ScimSearchRateAlgorithm algorithm,
        int elapsed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(TwoPerSecond(algorithm), cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        await GetAsync(client, Groups, "a", cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(elapsed));

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_ExhaustedDiscreteTokenBucketHalfwayThroughItsPeriod_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(TwoPerSecond(ScimSearchRateAlgorithm.DiscreteTokenBucket), cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        await GetAsync(client, Groups, "a", cancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(500));

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(ScimSearchRateAcquisition.Atomic)]
    [InlineData(ScimSearchRateAcquisition.ClientFirst)]
    [InlineData(ScimSearchRateAcquisition.InstallationFirst)]
    public async Task Search_FirstClientWithinClientAndAggregateBudget_Returns200(
        ScimSearchRateAcquisition mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneClientUnitPerAggregateSecond(mode), cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "first", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [InlineData(ScimSearchRateAcquisition.Atomic)]
    [InlineData(ScimSearchRateAcquisition.ClientFirst)]
    [InlineData(ScimSearchRateAcquisition.InstallationFirst)]
    public async Task Search_SecondClientWhileTheAggregateBudgetIsExhausted_Returns429(
        ScimSearchRateAcquisition mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneClientUnitPerAggregateSecond(mode), cancellationToken);
        await GetAsync(client, Users, "first", cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "second", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(ScimSearchRateAcquisition.Atomic)]
    [InlineData(ScimSearchRateAcquisition.InstallationFirst)]
    public async Task Search_ClientRejectedByTheAggregateBudgetWithoutClientCharge_Returns200AfterTheAggregateRefill(
        ScimSearchRateAcquisition mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneClientUnitPerAggregateSecond(mode), cancellationToken);
        await GetAsync(client, Users, "first", cancellationToken);
        await GetAsync(client, Users, "second", cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));

        // Act
        var reply = await GetAsync(client, Groups, "second", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_ClientChargedFirstAndRejectedByTheAggregateBudget_Returns429AfterTheAggregateRefill()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(
            OneClientUnitPerAggregateSecond(ScimSearchRateAcquisition.ClientFirst),
            cancellationToken);

        await GetAsync(client, Users, "first", cancellationToken);
        await GetAsync(client, Users, "second", cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));

        // Act
        var reply = await GetAsync(client, Groups, "second", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(0, "Users?count=0", "client.t1.s1/first")]
    [InlineData(2, "Groups?count=0", "client.t1.s2/first")]
    [InlineData(3, "Users?count=0", "client.t2.s1/first")]
    public async Task Search_ClientOfAnotherTenantOrSourceWithinTheAggregateBudget_Returns200(
        int precedingRequests,
        string path,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneClientUnitOfThreeAggregateUnits(), cancellationToken);
        await ReplayIdentityRequestsAsync(client, precedingRequests, cancellationToken);

        // Act
        var reply = await GetAsync(client, path, actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [InlineData(1, "Groups?count=0", "client.t1.s1/rotated")]
    [InlineData(4, "Users?count=0", "other.t2.s1/first")]
    public async Task Search_SameClientIdentityAgainOrAggregateBudgetExhausted_Returns429(
        int precedingRequests,
        string path,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneClientUnitOfThreeAggregateUnits(), cancellationToken);
        await ReplayIdentityRequestsAsync(client, precedingRequests, cancellationToken);

        // Act
        var reply = await GetAsync(client, path, actor, cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    private static ScimSearchRateOptions TwoPerSecond(
        ScimSearchRateAlgorithm algorithm
    ) => new()
    {
        Acquisition = ScimSearchRateAcquisition.ClientOnly,
        Client = new ScimSearchRateBudget(2, 2, TimeSpan.FromSeconds(1)) { Algorithm = algorithm },
    };

    private static ScimSearchRateOptions OneClientUnitPerAggregateSecond(
        ScimSearchRateAcquisition mode
    ) => new()
    {
        Acquisition = mode,
        Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1)),
        Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)),
    };

    private static ScimSearchRateOptions OneClientUnitOfThreeAggregateUnits() => new()
    {
        Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
        Aggregate = new ScimSearchRateBudget(3, 1, TimeSpan.FromDays(1)),
    };

    private static Task<Reply[]> SendDefaultBurstAsync(
        HttpClient first,
        HttpClient second,
        CancellationToken cancellationToken
    ) => Task.WhenAll(
        Enumerable
            .Range(0, 14)
            .Select(i => i % 2 == 0
                ? GetAsync(first, "Users?startIndex=1&count=0", "client/first", cancellationToken)
                : PostAsync(second, "Groups/.search", "client/rotated", Search, cancellationToken)));

    private static async Task ReplayIdentityRequestsAsync(
        HttpClient client,
        int requests,
        CancellationToken cancellationToken
    )
    {
        (string Path, string Actor)[] journey =
        [
            (Users, "client.t1.s1/first"), (Groups, "client.t1.s1/rotated"), (Groups, "client.t1.s2/first"),
            (Users, "client.t2.s1/first"),
        ];

        foreach (var (path, actor) in journey.Take(requests))
        {
            await GetAsync(client, path, actor, cancellationToken);
        }
    }
}
