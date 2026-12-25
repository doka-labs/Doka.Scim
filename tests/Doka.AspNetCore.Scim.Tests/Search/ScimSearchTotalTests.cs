using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>The total of a search when it is exact, estimated, unknown or cannot be read.</summary>
public sealed class ScimSearchTotalTests
{
    private const string Request = """{"count":1,"sortBy":"userName"}""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_IndexBehindTheLastMatch_ReturnsTheExactTotalWithoutResources(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (status, page) = await ScimCursorRequests.SearchAsync(
            host,
            post,
            ScimCursorRequests.Json("""{"startIndex":10,"count":2}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(3, ScimCursorRequests.Total(page));
        Assert.Empty(ScimCursorRequests.Values(page));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_CountQueryFails_ReturnsAnErrorInsteadOfAPageWithoutATotal(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var count = new CountFault();
        await using var host = await StartAsync(
            new ScimProviderTestPolicy { Interceptors = [count] },
            cancellationToken);

        count.Failure = _ => throw new InvalidOperationException("The count failed.");

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            post,
            ScimCursorRequests.Json("""{"count":2}"""),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.InternalServerError, null);
        Assert.Equal(1, count.Calls);
    }

    [Fact]
    public async Task Search_ReadBudgetExpiresDuringTheCount_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var count = new CountFault();
        await using var host = await StartAsync(
            new ScimProviderTestPolicy
            {
                Interceptors = [count],
                ConfigureServices = services => services
                    .AddSingleton<TimeProvider>(clock)
                    .AddSingleton(new ScimOperationBudgetOptions { Read = TimeSpan.FromSeconds(5) }),
            },
            cancellationToken);

        count.Failure = token =>
        {
            clock.Jump(TimeSpan.FromSeconds(5));

            return Task.Delay(Timeout.InfiniteTimeSpan, token);
        };

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            false,
            ScimCursorRequests.Json("""{"count":2}"""),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.ServiceUnavailable, null);
        Assert.Equal(1, count.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_NonEstimableTotal_IsOmittedOnTheFirstAndTheNextPage(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = Grant(new TestEstimator(null)) };
        await using var host = await StartAsync(policy, cancellationToken);

        // Act
        var first = await ScimCursorRequests.PageAsync(host, post, ScimCursorRequests.Json(Request), cancellationToken);

        var second = await ScimCursorRequests.PageAsync(
            host,
            post,
            ScimCursorRequests.With(ScimCursorRequests.Json(Request), ScimCursorRequests.Next(first)),
            cancellationToken);

        // Assert
        Assert.Equal(["alice"], ScimCursorRequests.Values(first));
        Assert.Null(ScimCursorRequests.Total(first));
        Assert.Equal(["bob"], ScimCursorRequests.Values(second));
        Assert.Null(ScimCursorRequests.Total(second));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public async Task Search_RequiredTotalThatCannotBeEstimated_Returns503(
        int count,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            SearchGrant = Grant(new TestEstimator(null), new ScimSearchOptions { RequireCursorTotal = true }),
        };

        await using var host = await StartAsync(policy, cancellationToken);

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            post,
            new JsonObject
            {
                ["cursor"] = "",
                ["count"] = count,
            },
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.ServiceUnavailable, null);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    public async Task Search_WrongEstimate_DoesNotEndOrExtendTheWalk(
        int estimate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = Grant(new TestEstimator(estimate)) };
        await using var host = await StartAsync(policy, cancellationToken);
        var names = new List<string?>();
        string? cursor = null;

        // Act
        do
        {
            var page = await ScimCursorRequests.PageAsync(
                host,
                false,
                ScimCursorRequests.With(ScimCursorRequests.Json(Request), cursor),
                cancellationToken);

            names.AddRange(ScimCursorRequests.Values(page));
            cursor = ScimCursorRequests.Text(page, "nextCursor");
        } while (cursor is not null
            && names.Count < 10);

        // Assert
        Assert.Equal(["alice", "bob", "carol"], names);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Search_FailingEstimator_ReturnsAnErrorInsteadOfAPageWithoutATotal(
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = Grant(new TestEstimator(null, true)) };
        await using var host = await StartAsync(policy, cancellationToken);

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            false,
            new JsonObject
            {
                ["cursor"] = "",
                ["count"] = count,
            },
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.InternalServerError, null);
    }

    private static ScimSearchGrant Grant(
        IScimSearchTotalEstimator estimator,
        ScimSearchOptions? options = null
    ) => new(null, "totals", options) { CursorEstimator = estimator };

    private static Task<ScimProviderTestHost> StartAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.StartAsync(policy, cancellationToken, "alice", "bob", "carol");

    private sealed class TestEstimator : IScimSearchTotalEstimator
    {
        private readonly long? _estimate;
        private readonly bool _fails;

        internal TestEstimator(
            long? estimate,
            bool fails = false
        )
        {
            _estimate = estimate;
            _fails = fails;
        }

        public string ContractId => "test-estimator";

        public Task<ScimSearchTotal> EstimateAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => _fails
            ? throw new InvalidOperationException("The estimate failed.")
            : Task.FromResult(
                _estimate is { } estimate
                    ? ScimSearchTotal.Estimated(estimate, "fixture")
                    : ScimSearchTotal.NotEstimable("fixture"));
    }

    /// <summary>Holds or fails the query that counts the matches of a search.</summary>
    private sealed class CountFault : DbCommandInterceptor
    {
        internal Func<CancellationToken, Task>? Failure { get; set; }

        internal int Calls { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Failure is { } failure
                && command.CommandText.Contains("COUNT(*)", StringComparison.Ordinal)
                && command.CommandText.Contains("ScimResources", StringComparison.Ordinal))
            {
                Calls++;
                await failure(cancellationToken);
            }

            return result;
        }
    }
}
