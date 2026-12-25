namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on the count a cursor carries and on the errors of a changed count, cursor or sort.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private static readonly string[] s_unacceptableCounts = ["1", "2", "0", "-1", "1001", "1.5", "\"broken\"", "null"];

    /// <summary>
    /// Gets the carriers, the callers and the counts a continuation of a count-free first page rejects.
    /// </summary>
    public static TheoryData<bool, string, string> UnacceptableCountCases { get; } = CountCases();

    [Theory]
    [MemberData(nameof(UnacceptableCountCases))]
    public async Task Search_CountWithTheCursorOfACountFreeFirstPage_IsRejectedAsInvalidCount(
        bool post,
        string actor,
        string count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = await ArrangeCountCursorsAsync(post, actor, cancellationToken);

        // Act
        var reply = await CountPageAsync(post, actor, count, cursors.Next, cancellationToken);

        // Assert
        AssertCountError(reply, "invalidCount");
    }

    [Theory]
    [InlineData(false, "inline-count")]
    [InlineData(true, "inline-count")]
    [InlineData(false, "reference")]
    [InlineData(true, "reference")]
    public async Task Search_CountWithThePreviousCursor_IsRejectedAsInvalidCount(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = await ArrangeCountCursorsAsync(post, actor, cancellationToken);

        // Act
        var reply = await CountPageAsync(post, actor, "1", cursors.Previous, cancellationToken);

        // Assert
        AssertCountError(reply, "invalidCount");
    }

    [Theory]
    [InlineData(false, "inline-count", "", "invalidCount")]
    [InlineData(true, "inline-count", "", "invalidCount")]
    [InlineData(false, "reference", "", "invalidCount")]
    [InlineData(true, "reference", "", "invalidCount")]
    [InlineData(false, "inline-count", "foreign", "invalidCursor")]
    [InlineData(true, "inline-count", "foreign", "invalidCursor")]
    [InlineData(false, "reference", "foreign", "invalidCursor")]
    [InlineData(true, "reference", "foreign", "invalidCursor")]
    public async Task Search_BrokenCountWithoutOrWithAnUnissuedCursor_IsRejectedWithTheFirstError(
        bool post,
        string actor,
        string? cursor,
        string scimType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeCountCursorsAsync(post, actor, cancellationToken);

        // Act
        var reply = await CountPageAsync(post, actor, "\"broken\"", cursor, cancellationToken);

        // Assert
        AssertCountError(reply, scimType);
    }

    [Theory]
    [InlineData(false, "inline-count")]
    [InlineData(true, "inline-count")]
    [InlineData(false, "reference")]
    [InlineData(true, "reference")]
    public async Task Search_CursorOfAnotherPrincipalWithAnUnacceptableCount_IsRejectedAsInvalidCursor(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = await ArrangeCountCursorsAsync(post, actor, cancellationToken);

        // Act
        var reply = await CountPageAsync(post, "other", "1001", cursors.Next, cancellationToken);

        // Assert
        AssertCountError(reply, "invalidCursor");
    }

    [Theory]
    [InlineData(false, "inline-count")]
    [InlineData(true, "inline-count")]
    [InlineData(false, "reference")]
    [InlineData(true, "reference")]
    public async Task Search_CursorWithAChangedSort_IsRejectedAsInvalidCursor(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = await ArrangeCountCursorsAsync(post, actor, cancellationToken);

        // Act
        var reply = await CountPageAsync(post, actor, "0", cursors.Next, cancellationToken, changeSort: true);

        // Assert
        AssertCountError(reply, "invalidCursor");
    }

    [Theory]
    [InlineData(false, "inline-count")]
    [InlineData(true, "inline-count")]
    [InlineData(false, "reference")]
    [InlineData(true, "reference")]
    public async Task Search_ContinuationOmittingTheExplicitCountOfItsFirstPage_IsRejectedAsInvalidCount(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeCountCursorsAsync(post, actor, cancellationToken);
        var first = await CountPageAsync(post, actor, "1", null, cancellationToken);
        var explicitToken = CursorOf(first.Body, "nextCursor");

        // Act
        var reply = await CountPageAsync(post, actor, null, explicitToken, cancellationToken);

        // Assert
        Assert.Equal("invalidCount", reply.ScimType);
    }

    [Theory]
    [InlineData("inline-count")]
    [InlineData("reference")]
    public async Task List_OffsetPageWithABrokenCount_ReportsNoScimType(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "first", "second");

        // Act
        var reply = await ReplyAsync("Users?startIndex=1&count=broken", actor, cancellationToken);

        // Assert
        Assert.False(reply.Body.ContainsKey("scimType"));
    }

    [Theory]
    [InlineData(false, "inline-count")]
    [InlineData(true, "inline-count")]
    [InlineData(false, "reference")]
    [InlineData(true, "reference")]
    public async Task Search_ContinuationAfterTheCursorExpired_IsRejectedAsExpiredCursor(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = await ArrangeCountCursorsAsync(post, actor, cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .ClockOffset = TimeSpan.FromMinutes(16);

        // Act
        var reply = await CountPageAsync(post, actor, null, cursors.Next, cancellationToken);

        // Assert
        Assert.Equal("expiredCursor", reply.ScimType);
    }

    [Theory]
    [InlineData(false, "inline-count")]
    [InlineData(true, "inline-count")]
    [InlineData(false, "reference")]
    [InlineData(true, "reference")]
    public async Task Search_UnacceptableCountWithAnExpiredCursor_IsRejectedAsInvalidCursor(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = await ArrangeCountCursorsAsync(post, actor, cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .ClockOffset = TimeSpan.FromMinutes(16);

        // Act
        var reply = await CountPageAsync(post, actor, "2", cursors.Next, cancellationToken);

        // Assert
        AssertCountError(reply, "invalidCursor");
    }

    [Fact]
    public async Task List_ContinuationWithoutTheDuplicatedCountOfItsFirstPage_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDuplicatedCountCursorAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync("Users?count=1&cursor=" + token, "duplicates", cancellationToken);

        // Assert
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    [Fact]
    public async Task List_ContinuationWithAnotherDuplicatedCount_IsRejectedAsInvalidCount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDuplicatedCountCursorAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync("Users?count=2&count=2&cursor=" + token, "duplicates", cancellationToken);

        // Assert
        Assert.Equal("invalidCount", reply.ScimType);
    }

    [Fact]
    public async Task List_ContinuationWithDifferentlySpelledDuplicateCounts_ReportsNoScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDuplicatedCountCursorAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync("Users?count=1&count=01&cursor=" + token, "duplicates", cancellationToken);

        // Assert
        Assert.False(reply.Body.ContainsKey("scimType"));
    }

    [Fact]
    public async Task PostSearch_CountMovedFromTheBodyToTheUri_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = await ArrangeBodyCountCursorAsync(cancellationToken);

        // Act
        using var moved = await SendAsync("Users/.search?count=1", "alice", body, cancellationToken);

        // Assert
        Assert.Equal("invalidCursor", (string?)(await BodyAsync(moved, cancellationToken))["scimType"]);
    }

    [Fact]
    public async Task PostSearch_CountInTheBodyAndInTheUri_ReportsNoScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = await ArrangeBodyCountCursorAsync(cancellationToken);
        body["count"] = 1;

        // Act
        using var conflict = await SendAsync("Users/.search?count=1", "alice", body, cancellationToken);

        // Assert
        Assert.False((await BodyAsync(conflict, cancellationToken)).ContainsKey("scimType"));
    }

    [Fact]
    public async Task List_FirstPageOfARetainedCursor_CountsEveryGrantedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b", "c");

        // Act
        var first = await PageAsync("Users?sortBy=userName&count=1", "retain", cancellationToken);

        // Assert
        Assert.Equal(3, (int?)first["totalResults"]);
    }

    [Fact]
    public async Task List_RetainedContinuationAfterTheGrantNarrowed_CountsAndReturnsOnlyStillGrantedUsers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b", "c");
        var rows = (await PageAsync("Users?sortBy=userName", "retain", cancellationToken))["Resources"]
            ?.AsArray()
            ?? throw new InvalidOperationException("The listing is empty.");

        var token = CursorOf(
            await PageAsync("Users?sortBy=userName&count=1", "retain", cancellationToken),
            "nextCursor");

        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.Allowed = [(string?)rows[0]?["id"] ?? string.Empty, (string?)rows[2]?["id"] ?? string.Empty];
        policy.Revision = "only-a-and-c";

        // Act
        var current = await PageAsync("Users?sortBy=userName&count=1&cursor=" + token, "retain", cancellationToken);

        // Assert
        Assert.Equal(2, (int?)current["totalResults"]);
        Assert.Equal("c", FirstUserName(current));
    }

    [Fact]
    public async Task List_CountOnlyUnderAnEstimatingPolicy_ReturnsTheEstimate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);

        // Act
        var page = await PageAsync("Users?count=0", "estimated", cancellationToken);

        // Assert
        Assert.Equal(42, (int?)page["totalResults"]);
    }

    [Fact]
    public async Task List_CountOnlyUnderAnUnknownTotalPolicy_OmitsTheTotal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);

        // Act
        var reply = await ReplyAsync("Users?count=0", "unknown", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Null(reply.Body["totalResults"]);
    }

    [Fact]
    public async Task List_CountOnlyUnderARequiredTotalPolicy_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);

        // Act
        var reply = await ReplyAsync("Users?count=0", "required", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [InlineData("Users?startIndex=1&count=0", 1)]
    [InlineData("Users?filter=userName%20eq%20%22nobody%22", 0)]
    public async Task List_OffsetOrEmptyResultUnderAnEstimatingPolicy_ReturnsTheExactTotal(
        string path,
        int total
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("alice", cancellationToken);

        // Act
        var page = await PageAsync(path, "estimated", cancellationToken);

        // Assert
        Assert.Equal(total, (int?)page["totalResults"]);
    }

    [Theory]
    [InlineData("estimated")]
    [InlineData("unknown")]
    [InlineData("required")]
    public async Task List_FirstCursorPageHoldingEveryMatch_ReportsItsRowsAsTheExactTotal(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alice", "bob");

        // Act
        var page = await PageAsync("Users?count=2", actor, cancellationToken);

        // Assert
        Assert.Equal(2, (int?)page["totalResults"]);
        Assert.False(page.ContainsKey("nextCursor"));
    }

    [Fact]
    public async Task List_FirstCursorPageWithAFollowingPage_ReportsTheEstimate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alice", "bob");

        // Act
        var page = await PageAsync("Users?count=1", "estimated", cancellationToken);

        // Assert
        Assert.Equal(42, (int?)page["totalResults"]);
    }

    [Fact]
    public async Task List_QualifiedNonEstimableView_ReturnsThePageWithoutATotal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "one", "two");
        App.Services.GetRequiredService<FixturePolicies>()
            .View = new InvalidResultFixture(App.Services.GetRequiredService<IServiceScopeFactory>(), "unknown");

        // Act
        var reply = await ReplyAsync("Users?count=1", "snapshot", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Null(reply.Body["totalResults"]);
        Assert.Single(
            reply
                .Body["Resources"]
                ?.AsArray()
            ?? []);
    }

    private static TheoryData<bool, string, string> CountCases()
    {
        var cases = new TheoryData<bool, string, string>();
        foreach (var post in new[] { false, true })
        {
            foreach (var actor in new[] { "inline-count", "reference" })
            {
                foreach (var count in s_unacceptableCounts)
                {
                    cases.Add(post, actor, count);
                }
            }
        }

        return cases;
    }

    private static void AssertCountError(
        SearchReply reply,
        string scimType
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal(scimType, reply.ScimType);
        Assert.False(reply.Body.ContainsKey("Resources"));
        Assert.False(reply.Body.ContainsKey("nextCursor"));
    }

    /// <summary>Creates two users and returns both cursors of the second count-free page.</summary>
    private async Task<CountCursors> ArrangeCountCursorsAsync(
        bool post,
        string actor,
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        var first = await CountPageAsync(post, actor, null, null, cancellationToken);
        var token = CursorOf(first.Body, "nextCursor");
        var next = await CountPageAsync(post, actor, null, token, cancellationToken);

        return new CountCursors(token, CursorOf(next.Body, "previousCursor"));
    }

    /// <summary>
    /// Searches users with the count in the POST body or in the URI and with the cursor and the sort in the URI.
    /// </summary>
    private async Task<SearchReply> CountPageAsync(
        bool post,
        string actor,
        string? count,
        string? cursor,
        CancellationToken cancellationToken,
        bool changeSort = false
    )
    {
        List<string> query = [];
        var document = new JsonObject { ["schemas"] = new JsonArray(SearchSchema) };
        if (count is not null && post)
        {
            document["count"] = JsonNode.Parse(count);
        }

        if (count is not null
            && !post)
        {
            query.Add("count=" + Uri.EscapeDataString(count.Trim('"')));
        }

        if (cursor is not null)
        {
            query.Add("cursor=" + cursor);
        }

        if (changeSort)
        {
            query.Add("sortBy=userName");
        }

        using var response = await SendAsync(
            (post
                ? "Users/.search?"
                : "Users?")
            + string.Join('&', query),
            actor,
            post
                ? document
                : null,
            cancellationToken);

        return new SearchReply(response.StatusCode, await BodyAsync(response, cancellationToken));
    }

    /// <summary>Creates two users and returns the cursor of a first page whose count appears twice.</summary>
    private async Task<string> ArrangeDuplicatedCountCursorAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        return CursorOf(await PageAsync("Users?count=1&count=%31", "duplicates", cancellationToken), "nextCursor");
    }

    /// <summary>
    /// Creates two users and returns a POST body that carries the cursor of a body count without a count.
    /// </summary>
    private async Task<JsonObject> ArrangeBodyCountCursorAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 1,
        };

        using var original = await SendAsync("Users/.search", "alice", body, cancellationToken);
        original.EnsureSuccessStatusCode();
        var token = CursorOf(await BodyAsync(original, cancellationToken), "nextCursor");
        body.Remove("count");
        body["cursor"] = token;

        return body;
    }

    /// <summary>The next cursor of a first page and the previous cursor of the page after it.</summary>
    private sealed record CountCursors(
        string Next,
        string Previous
    );
}
