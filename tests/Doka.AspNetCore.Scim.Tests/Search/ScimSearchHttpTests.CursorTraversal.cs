namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on single cursor steps in both directions and on the positions a cursor keeps.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const string KeysetQuery = "Users?count=1&sortBy=userName";

    [Fact]
    public async Task List_FirstKeysetPage_ReturnsTheFirstUserWithTheTotalAndOnlyANextCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");

        // Act
        var page = await PageAsync(KeysetQuery, "alice", cancellationToken);

        // Assert
        Assert.Equal(3, (int?)page["totalResults"]);
        Assert.Equal("alice", FirstUserName(page));
        Assert.Null(page["previousCursor"]);
        Assert.NotNull(page["nextCursor"]);
    }

    [Fact]
    public async Task List_NextKeysetCursor_ReturnsTheSecondUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeFirstKeysetCursorAsync(cancellationToken);

        // Act
        var page = await PageAsync(KeysetQuery + "&cursor=" + token, "alice", cancellationToken);

        // Assert
        Assert.Equal("bob", FirstUserName(page));
    }

    [Fact]
    public async Task List_PreviousKeysetCursorOfTheSecondPage_ReturnsTheFirstUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeFirstKeysetCursorAsync(cancellationToken);
        var second = await PageAsync(KeysetQuery + "&cursor=" + token, "alice", cancellationToken);

        // Act
        var page = await PageAsync(
            KeysetQuery + "&cursor=" + CursorOf(second, "previousCursor"),
            "alice",
            cancellationToken);

        // Assert
        Assert.Equal("alice", FirstUserName(page));
    }

    [Fact]
    public async Task List_KeysetCursorOfAnotherActor_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeFirstKeysetCursorAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync(KeysetQuery + "&cursor=" + token, "other", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    [Fact]
    public async Task List_KeysetCursorWithAnotherCount_IsRejectedAsInvalidCount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var token = await ArrangeFirstKeysetCursorAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync("Users?count=2&sortBy=userName&cursor=" + token, "alice", cancellationToken);

        // Assert
        Assert.Equal("invalidCount", reply.ScimType);
    }

    [Fact]
    public async Task List_CursorIssuedBeforeTheServiceSwitchedToOffset_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var issued = await ArrangeSwitchToOffsetAsync(cancellationToken);

        // Act
        var reply = await ReplyAsync(
            "Users?cursor=" + issued.Token + "&startIndex=1&count=1",
            "mixed",
            cancellationToken);

        // Assert
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    [Fact]
    public async Task List_UnissuedCursorBesideAStartIndexAfterTheSwitchToOffset_ReturnsTheOffsetPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeSwitchToOffsetAsync(cancellationToken);

        // Act
        var page = await PageAsync("Users?cursor=irrelevant&startIndex=2&count=1", "mixed", cancellationToken);

        // Assert
        Assert.Equal(2, (int?)page["startIndex"]);
    }

    [Fact]
    public async Task List_CursorOfAnotherReplicaThatUsesOffset_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var issued = await ArrangeSwitchToOffsetAsync(cancellationToken);
        await using var independent = new ScimSearchHttpTests();
        await independent.InitializeAsync();
        independent.App.Services.GetRequiredService<FixturePolicies>()
            .Mixed = ScimPaginationMethod.Offset;

        // Act
        var reply = await independent.ReplyAsync(
            "Users?cursor=" + issued.Token + "&startIndex=1&count=1",
            "mixed",
            cancellationToken);

        // Assert
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    [Fact]
    public async Task List_ByteTargetBelowOneResource_ReturnsOneResourcePerPageWithTheTotal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");

        // Act
        var page = await PageAsync("Users?sortBy=userName", "tiny", cancellationToken);

        // Assert
        Assert.Equal(1, (int?)page["itemsPerPage"]);
        Assert.Equal(3, (int?)page["totalResults"]);
        Assert.Equal("alice", FirstUserName(page));
    }

    [Fact]
    public async Task List_NextCursorUnderTheByteTarget_ReturnsTheSecondUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");
        var first = await PageAsync("Users?sortBy=userName", "tiny", cancellationToken);

        // Act
        var page = await PageAsync(
            "Users?sortBy=userName&cursor=" + CursorOf(first, "nextCursor"),
            "tiny",
            cancellationToken);

        // Assert
        Assert.Equal("bob", FirstUserName(page));
    }

    [Fact]
    public async Task List_PreviousCursorUnderTheByteTarget_ReturnsTheFirstUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");
        var first = await PageAsync("Users?sortBy=userName", "tiny", cancellationToken);
        var second = await PageAsync(
            "Users?sortBy=userName&cursor=" + CursorOf(first, "nextCursor"),
            "tiny",
            cancellationToken);

        // Act
        var page = await PageAsync(
            "Users?sortBy=userName&cursor=" + CursorOf(second, "previousCursor"),
            "tiny",
            cancellationToken);

        // Assert
        Assert.Equal("alice", FirstUserName(page));
    }

    [Fact]
    public async Task List_OffsetUnderTheByteTarget_ReturnsOneResourceFromTheStartIndex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");

        // Act
        var page = await PageAsync("Users?sortBy=userName&startIndex=2", "tiny", cancellationToken);

        // Assert
        Assert.Equal(1, (int?)page["itemsPerPage"]);
        Assert.Equal("bob", FirstUserName(page));
    }

    [Fact]
    public async Task List_HostDefaultOrder_ReturnsTheLastUserFirst()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alpha", "bravo");

        // Act
        var page = await PageAsync("Users?count=1", "ordering", cancellationToken);

        // Assert
        Assert.Equal("bravo", FirstUserName(page));
    }

    [Theory]
    [InlineData("Users?sortBy=userName")]
    [InlineData("Users?startIndex=1&sortOrder=ascending")]
    public async Task List_ClientSortParameter_OverridesTheHostDefaultOrder(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alpha", "bravo");

        // Act
        var page = await PageAsync(path, "ordering", cancellationToken);

        // Assert
        Assert.Equal("alpha", FirstUserName(page));
    }

    [Fact]
    public async Task List_CursorAfterTheHostDefaultOrderChanged_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "alpha", "bravo");
        var cursor = CursorOf(await PageAsync("Users?count=1", "ordering", cancellationToken), "nextCursor");
        App.Services.GetRequiredService<FixturePolicies>()
            .DefaultDescending = false;

        // Act
        var reply = await ReplyAsync("Users?count=1&cursor=" + cursor, "ordering", cancellationToken);

        // Assert
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    private async Task CreateUsersAsync(
        CancellationToken cancellationToken,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            await CreateAsync(name, cancellationToken);
        }
    }

    /// <summary>Creates three users and returns the next cursor of their first keyset page.</summary>
    private async Task<string> ArrangeFirstKeysetCursorAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "alice", "bob", "charlie");
        return CursorOf(await PageAsync(KeysetQuery, "alice", cancellationToken), "nextCursor");
    }

    /// <summary>
    /// Issues a cursor while the mixed caller prefers cursors and lets the service switch the caller to offset
    /// pagination.
    /// </summary>
    private async Task<IssuedCursor> ArrangeSwitchToOffsetAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.Mixed = ScimPaginationMethod.Cursor;
        var token = CursorOf(
            await PageAsync("Users?cursor=&startIndex=1&count=1", "mixed", cancellationToken),
            "nextCursor");

        policy.Mixed = ScimPaginationMethod.Offset;

        return new IssuedCursor(token);
    }

    /// <summary>A cursor as the service issued it.</summary>
    private sealed record IssuedCursor(string Token);
}
