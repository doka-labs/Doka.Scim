namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases that walk cursor pages to the end and back, across deletions and under a byte target.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const string EnvelopePath = "Users?count=3&sortBy=userName&attributes=userName,displayName";

    private static readonly string[] s_walkNames = ["alice", "bob", "charlie", "david", "ellen"];

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Search_CursorWalkForward_ReturnsEveryPageInOrderWithItsLinksAndTheTotal(
        bool post,
        bool shortPages
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, s_walkNames);
        var expected = WalkChunks(shortPages);

        // Act
        // WHY: Each page continues from the cursor of the page before, so the walk is one ordered sequence.
        var pages = await WalkAsync(post, shortPages, null, "nextCursor", expected.Length, cancellationToken);

        // Assert
        AssertWalk(
            pages,
            Enumerable
                .Range(0, expected.Length)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            expected);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Search_CursorWalkBackFromTheLastPage_ReturnsEveryPageInOrderWithItsLinksAndTheTotal(
        bool post,
        bool shortPages
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, s_walkNames);
        var expected = WalkChunks(shortPages);
        var last = (await WalkAsync(post, shortPages, null, "nextCursor", expected.Length, cancellationToken))[^1];

        // Act
        // WHY: Each page continues from the cursor of the page before, so the walk is one ordered sequence.
        var pages = await WalkAsync(post, shortPages, last, "previousCursor", expected.Length - 1, cancellationToken);

        // Assert
        AssertWalk(
            pages,
            Enumerable
                .Range(0, expected.Length - 1)
                .Reverse()

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            expected);
    }

    [Theory]
    [InlineData(false, "alice")]
    [InlineData(true, "alice")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    public async Task Search_NextCursorAfterItsAnchorWasDeleted_ReturnsTheFollowingUserWithoutAPreviousLink(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDeletedAnchorAsync(post, actor, false, cancellationToken);

        // Act
        var current = await LivePageAsync(post, actor, token, cancellationToken);

        // Assert
        Assert.Equal("bob", FirstUserName(current));
        Assert.False(current.ContainsKey("previousCursor"));
    }

    [Theory]
    [InlineData(false, "alice")]
    [InlineData(true, "alice")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    public async Task Search_NextCursorOfTheContinuationAfterDeletion_ReturnsTheLastUser(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDeletedAnchorAsync(post, actor, false, cancellationToken);
        var current = await LivePageAsync(post, actor, token, cancellationToken);

        // Act
        var remaining = await LivePageAsync(post, actor, CursorOf(current, "nextCursor"), cancellationToken);

        // Assert
        Assert.Equal("charlie", FirstUserName(remaining));
    }

    [Theory]
    [InlineData(false, "alice")]
    [InlineData(true, "alice")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    public async Task Search_PreviousCursorAfterItsAnchorWasDeleted_ReturnsThePrecedingUserWithoutANextLink(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDeletedAnchorAsync(post, actor, true, cancellationToken);

        // Act
        var current = await LivePageAsync(post, actor, token, cancellationToken);

        // Assert
        Assert.Equal("bob", FirstUserName(current));
        Assert.False(current.ContainsKey("nextCursor"));
    }

    [Theory]
    [InlineData(false, "alice")]
    [InlineData(true, "alice")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    public async Task Search_PreviousCursorOfTheContinuationAfterDeletion_ReturnsTheFirstUser(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDeletedAnchorAsync(post, actor, true, cancellationToken);
        var current = await LivePageAsync(post, actor, token, cancellationToken);

        // Act
        var remaining = await LivePageAsync(post, actor, CursorOf(current, "previousCursor"), cancellationToken);

        // Assert
        Assert.Equal("alice", FirstUserName(remaining));
    }

    [Theory]
    [InlineData(false, "alice")]
    [InlineData(true, "alice")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    public async Task Search_PreviousCursorAfterEveryEarlierUserWasDeleted_ReturnsAnEmptyPageWithANextLink(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDeletedStartAsync(post, actor, cancellationToken);

        // Act
        var current = await LivePageAsync(post, actor, token, cancellationToken);

        // Assert
        Assert.Empty(UserNames(current));
        Assert.True(current.ContainsKey("nextCursor"));
        Assert.False(current.ContainsKey("previousCursor"));
    }

    [Theory]
    [InlineData(false, "alice")]
    [InlineData(true, "alice")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    public async Task Search_NextCursorOfAnEmptyBackwardPage_ReturnsTheFirstRemainingUserAtIndexOne(
        bool post,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDeletedStartAsync(post, actor, cancellationToken);
        var empty = await LivePageAsync(post, actor, token, cancellationToken);

        // Act
        var current = await LivePageAsync(post, actor, CursorOf(empty, "nextCursor"), cancellationToken);

        // Assert
        Assert.Equal("bob", FirstUserName(current));
        Assert.Equal(1, (int?)current["startIndex"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_PreviousCursorAfterEveryUserWasDeleted_ReturnsAnEmptyPageWithoutLinks(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeDeletedStartAsync(post, "alice", cancellationToken);
        await DeleteEveryUserAsync(cancellationToken);

        // Act
        var current = await LivePageAsync(post, "alice", token, cancellationToken);

        // Assert
        Assert.Equal(0, (int?)current["totalResults"]);
        Assert.False(current.ContainsKey("nextCursor"));
    }

    [Fact]
    public async Task List_ByteTargetOfThreeLargeRows_TrimsTheFarthestRowFromEveryForwardPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await ArrangeLargeRowsAsync(cancellationToken);

        // Act
        // WHY: Each page continues from the cursor of the page before, so the walk is one ordered sequence.
        var first = await EnvelopePageAsync(null, cancellationToken);
        var middle = await EnvelopePageAsync(CursorOf(first.Page, "nextCursor"), cancellationToken);
        var last = await EnvelopePageAsync(CursorOf(middle.Page, "nextCursor"), cancellationToken);

        // Assert
        Assert.Equal(
            [["aa", "bb"], ["cc", "dd"], ["ee", "ff"]],
            new[] { first, middle, last }.Select(page => UserNames(page.Page)));

        Assert.All(new[] { first, middle, last }, page => Assert.InRange(page.Bytes, 1, target));
        Assert.False(last.Page.ContainsKey("nextCursor"));
    }

    [Fact]
    public async Task List_ByteTargetOfThreeLargeRows_TrimsTheFarthestRowFromEveryBackwardPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await ArrangeLargeRowsAsync(cancellationToken);
        var first = await EnvelopePageAsync(null, cancellationToken);
        var middle = await EnvelopePageAsync(CursorOf(first.Page, "nextCursor"), cancellationToken);
        var last = await EnvelopePageAsync(CursorOf(middle.Page, "nextCursor"), cancellationToken);

        // Act
        // WHY: Each page continues from the cursor of the page before, so the walk is one ordered sequence.
        var backMiddle = await EnvelopePageAsync(CursorOf(last.Page, "previousCursor"), cancellationToken);
        var backFirst = await EnvelopePageAsync(CursorOf(backMiddle.Page, "previousCursor"), cancellationToken);

        // Assert
        Assert.Equal(
            [["cc", "dd"], ["aa", "bb"]],
            new[] { backMiddle, backFirst }.Select(page => UserNames(page.Page)));

        Assert.All(new[] { backMiddle, backFirst }, page => Assert.InRange(page.Bytes, 1, target));
        Assert.False(backFirst.Page.ContainsKey("previousCursor"));
    }

    private static string[][] WalkChunks(
        bool shortPages
    ) => s_walkNames
        .Chunk(
            shortPages
                ? 1
                : 2)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>
    /// Asserts that the pages carry the expected chunks of the walk, the item count, the total, the links that
    /// exist at their position, URL-safe cursors and the list response schema.
    /// </summary>
    private static void AssertWalk(
        JsonObject[] pages,
        int[] positions,
        string[][] expected
    )
    {
        Assert.Equal(positions.Select(index => expected[index]), pages.Select(UserNames));
        Assert.Equal(
            positions.Select(index => (int?)expected[index].Length),
            pages.Select(page => (int?)page["itemsPerPage"]));

        Assert.All(pages, page => Assert.Equal(5, (int?)page["totalResults"]));
        Assert.Equal(positions.Select(index => index > 0), pages.Select(page => page.ContainsKey("previousCursor")));
        Assert.Equal(
            positions.Select(index => index < expected.Length - 1),
            pages.Select(page => page.ContainsKey("nextCursor")));

        var tokens = pages
            .SelectMany(page => new[] { page["previousCursor"], page["nextCursor"] })
            .OfType<JsonNode>()
            .Select(token => (string?)token)
            .ToArray();

        Assert.All(tokens, token => Assert.Matches("^[A-Za-z0-9._~-]+$", token));
        Assert.All(
            pages,
            page => Assert.Equal(
                "urn:ietf:params:scim:api:messages:2.0:ListResponse",
                (string?)Assert.Single(
                    page["schemas"]
                        ?.AsArray()
                    ?? [])));
    }

    /// <summary>Reads pages of two users, or of one for the short-page caller, following the given link.</summary>
    private async Task<JsonObject[]> WalkAsync(
        bool post,
        bool shortPages,
        JsonObject? from,
        string link,
        int count,
        CancellationToken cancellationToken
    )
    {
        var actor = shortPages
            ? "tiny"
            : "alice";

        List<JsonObject> pages = [];
        var current = from;
        while (pages.Count < count)
        {
            current = await CursorPageAsync(
                post,
                actor,
                current is null
                    ? string.Empty
                    : CursorOf(current, link),
                cancellationToken);

            pages.Add(current);
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return pages.ToArray();
    }

    private async Task<JsonObject> CursorPageAsync(
        bool post,
        string actor,
        string cursor,
        CancellationToken cancellationToken
    )
    {
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 2,
            ["sortBy"] = "userName",
            ["cursor"] = cursor,
        };

        using var response = await SendAsync(
            post
                ? "Users/.search"
                : "Users?count=2&sortBy=userName&cursor=" + cursor,
            actor,
            post
                ? body
                : null,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }

    /// <summary>
    /// Creates three users, walks to the anchor page (the first one, or the last one when going backward), deletes
    /// its user and returns the cursor that pointed away from it.
    /// </summary>
    private async Task<string> ArrangeDeletedAnchorAsync(
        bool post,
        string actor,
        bool backward,
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");
        var anchor = await LivePageAsync(post, actor, null, cancellationToken);
        if (backward)
        {
            var middle = await LivePageAsync(post, actor, CursorOf(anchor, "nextCursor"), cancellationToken);
            anchor = await LivePageAsync(post, actor, CursorOf(middle, "nextCursor"), cancellationToken);
        }

        var token = CursorOf(
            anchor,
            backward
                ? "previousCursor"
                : "nextCursor");

        await DeleteUserAsync(anchor["Resources"]?[0], cancellationToken);

        return token;
    }

    /// <summary>
    /// Creates three users, walks to the second page, deletes the user of the first page and returns the cursor that
    /// pointed to it.
    /// </summary>
    private async Task<string> ArrangeDeletedStartAsync(
        bool post,
        string actor,
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");
        var first = await LivePageAsync(post, actor, null, cancellationToken);
        var second = await LivePageAsync(post, actor, CursorOf(first, "nextCursor"), cancellationToken);
        await DeleteUserAsync(first["Resources"]?[0], cancellationToken);

        return CursorOf(second, "previousCursor");
    }

    private async Task DeleteEveryUserAsync(
        CancellationToken cancellationToken
    )
    {
        var page = await PageAsync("Users?startIndex=1", "alice", cancellationToken);
        foreach (var user in page["Resources"]
                ?.AsArray()
            ?? [])
        {
            await DeleteUserAsync(user, cancellationToken);
        }
    }

    private async Task DeleteUserAsync(
        JsonNode? user,
        CancellationToken cancellationToken
    )
    {
        var id = (string?)user?["id"] ?? throw new InvalidOperationException("The page holds no resource.");
        using var deleted = await SendAsync("Users/" + id, "alice", null, HttpMethod.Delete, cancellationToken);
        deleted.EnsureSuccessStatusCode();
    }

    private async Task<JsonObject> LivePageAsync(
        bool post,
        string actor,
        string? cursor,
        CancellationToken cancellationToken
    )
    {
        const string query = "Users?sortBy=userName&count=1";
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["sortBy"] = "userName",
            ["count"] = 1,
        };

        if (cursor is not null)
        {
            body["cursor"] = cursor;
        }

        using var response = await SendAsync(
            post
                ? "Users/.search"
                : cursor is null
                    ? query
                    : query + "&cursor=" + cursor,
            actor,
            post
                ? body
                : null,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }

    /// <summary>
    /// Creates six users with 8 KiB display names and sets the page byte target to the size of three rows; returns
    /// the target.
    /// </summary>
    private async Task<int> ArrangeLargeRowsAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: A trimmed row must leave space for two 2048-byte cursors and the list envelope.
        const int displayBytes = 8192;
        foreach (var name in new[]
            {
                "aa",
                "bb",
                "cc",
                "dd",
                "ee",
                "ff",
            })
        {
            using var created = await SendAsync(
                "Users",
                "all",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                    ["userName"] = name,
                    ["displayName"] = new string('x', displayBytes),
                },
                cancellationToken);

            created.EnsureSuccessStatusCode();
        }

        var sample = await PageAsync(EnvelopePath, "all", cancellationToken);
        var resources = sample["Resources"]
                ?.AsArray()
            ?? [];

        if (resources.Count != 3)
        {
            throw new InvalidOperationException("The sample page does not hold three rows.");
        }

        var target = resources.Sum(row => JsonSerializer.SerializeToUtf8Bytes(row)
            .Length);

        App.Services.GetRequiredService<FixturePolicies>()
            .PageByteTarget = target;

        return target;
    }

    private async Task<EnvelopePage> EnvelopePageAsync(
        string? cursor,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(
            cursor is null
                ? EnvelopePath
                : EnvelopePath + "&cursor=" + cursor,
            "all",
            cancellationToken);

        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var page = JsonNode
                .Parse(bytes)
                ?.AsObject()
            ?? throw new InvalidOperationException("The page is empty.");

        return new EnvelopePage(bytes.Length, page);
    }

    /// <summary>The serialized size and the content of one page.</summary>
    private sealed record EnvelopePage(
        int Bytes,
        JsonObject Page
    );
}
