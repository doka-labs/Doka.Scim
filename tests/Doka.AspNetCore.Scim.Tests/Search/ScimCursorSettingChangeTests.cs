using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>Changes one setting of the search grant while a cursor is outstanding.</summary>
public sealed class ScimCursorSettingChangeTests
{
    private const string Request = """{"count":1,"sortBy":"userName"}""";

    private const string DeepRequest =
        """{"count":1,"sortBy":"userName","filter":"((((userName pr))) and userName pr)"}""";

    [Theory]
    [InlineData("default page size", false)]
    [InlineData("default page size", true)]
    [InlineData("maximum page size", false)]
    [InlineData("maximum page size", true)]
    [InlineData("page byte target", false)]
    [InlineData("page byte target", true)]
    [InlineData("no page byte target", false)]
    [InlineData("required total", false)]
    [InlineData("required total", true)]
    [InlineData("other estimator", false)]
    [InlineData("consistent view", false)]
    [InlineData("consistent view", true)]
    public async Task Search_CursorIssuedBeforeASettingChanged_Returns400InvalidCursor(
        string setting,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = Grant("unchanged") };
        await using var host = await ScimCursorRequests.StartAsync(policy, cancellationToken, "alice", "bob");
        var first = await ScimCursorRequests.PageAsync(host, post, ScimCursorRequests.Json(Request), cancellationToken);

        policy.SearchGrant = Grant(setting);

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            post,
            ScimCursorRequests.With(ScimCursorRequests.Json(Request), ScimCursorRequests.Next(first)),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCursor");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_CursorUnderAnEqualButNewGrant_ReturnsTheNextPage(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = Grant("unchanged") };
        await using var host = await ScimCursorRequests.StartAsync(policy, cancellationToken, "alice", "bob");
        var first = await ScimCursorRequests.PageAsync(host, post, ScimCursorRequests.Json(Request), cancellationToken);

        policy.SearchGrant = Grant("unchanged");

        // Act
        var (status, page) = await ScimCursorRequests.SearchAsync(
            host,
            post,
            ScimCursorRequests.With(ScimCursorRequests.Json(Request), ScimCursorRequests.Next(first)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["bob"], ScimCursorRequests.Values(page));
    }

    [Theory]
    [InlineData(3, 100, 65_536)]
    [InlineData(32, 1, 65_536)]
    [InlineData(32, 100, 10)]
    public async Task Search_CursorOfAFilterAboveLoweredLimits_ReturnsAnErrorWithoutResources(
        int depth,
        int conditions,
        int bytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = LimitedGrant(new ScimFilterLimits()) };
        await using var host = await ScimCursorRequests.StartAsync(policy, cancellationToken, "alice", "bob");
        var first = await ScimCursorRequests.PageAsync(
            host,
            false,
            ScimCursorRequests.Json(DeepRequest),
            cancellationToken);

        policy.SearchGrant = LimitedGrant(new ScimFilterLimits(depth, conditions, bytes));

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            false,
            ScimCursorRequests.With(ScimCursorRequests.Json(DeepRequest), ScimCursorRequests.Next(first)),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, null);
    }

    [Fact]
    public async Task Search_CursorOfAFilterWithinRaisedLimits_Returns400InvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { SearchGrant = LimitedGrant(new ScimFilterLimits()) };
        await using var host = await ScimCursorRequests.StartAsync(policy, cancellationToken, "alice", "bob");
        var first = await ScimCursorRequests.PageAsync(
            host,
            false,
            ScimCursorRequests.Json(DeepRequest),
            cancellationToken);

        policy.SearchGrant = LimitedGrant(new ScimFilterLimits(maximumDepth: 40));

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            false,
            ScimCursorRequests.With(ScimCursorRequests.Json(DeepRequest), ScimCursorRequests.Next(first)),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCursor");
    }

    [Theory]
    [InlineData("")]
    [InlineData("live-keyset-v1")]
    public async Task Search_ConsistentViewWithoutADistinctContract_Returns503(
        string contract
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            SearchGrant = new ScimSearchGrant(null, "settings") { Consistency = new UnreachedView(contract) },
        };

        await using var host = await ScimCursorRequests.StartAsync(policy, cancellationToken, "alice");

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            false,
            ScimCursorRequests.Json(Request),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.ServiceUnavailable, null);
    }

    private static ScimSearchGrant LimitedGrant(
        ScimFilterLimits limits
    ) => new(null, "limits", new ScimSearchOptions { FilterLimits = limits });

    private static ScimSearchGrant Grant(
        string setting
    )
    {
        var options = new ScimSearchOptions();
        options = setting switch
        {
            "default page size" => options with { DefaultPageSize = 50 },
            "maximum page size" => options with { MaximumPageSize = 500 },
            "page byte target" => options with { PageByteTarget = 1024 },
            "no page byte target" => options with { PageByteTarget = null },
            "required total" => options with { RequireCursorTotal = true },
            _ => options,
        };

        return new ScimSearchGrant(null, "settings", options)
        {
            CursorEstimator = new FixedEstimator(
                setting == "other estimator"
                    ? "estimator-2"
                    : "estimator-1"),
            Consistency = setting == "consistent view"
                ? new UnreachedView("view-1")
                : null,
        };
    }

    private sealed class FixedEstimator : IScimSearchTotalEstimator
    {
        internal FixedEstimator(
            string contract
        )
        {
            ContractId = contract;
        }

        public string ContractId { get; }

        public Task<ScimSearchTotal> EstimateAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => Task.FromResult(ScimSearchTotal.Estimated(2, "fixture"));
    }

    /// <summary>A view of the host whose search must not run for a refused request.</summary>
    private sealed class UnreachedView : IScimSearchConsistency
    {
        internal UnreachedView(
            string contract
        )
        {
            ContractId = contract;
        }

        public string ContractId { get; }

        public Task<ScimIdentityPage> SearchAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The refused request reached the view.");

        public Task<ScimIdentityPage> SearchAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The refused request reached the view.");
    }
}
