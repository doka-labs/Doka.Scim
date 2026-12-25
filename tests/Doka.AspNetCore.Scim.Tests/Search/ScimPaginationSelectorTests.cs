using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>Requests that name a cursor and a start index at once, or a method the caller may not use.</summary>
public sealed class ScimPaginationSelectorTests
{
    [Theory]
    [InlineData("""{"cursor":"","startIndex":1}""", false)]
    [InlineData("""{"cursor":"","startIndex":1}""", true)]
    [InlineData("""{"cursor":"","startIndex":0}""", false)]
    [InlineData("""{"cursor":"","startIndex":0}""", true)]
    [InlineData("""{"cursor":"","startIndex":-1}""", false)]
    [InlineData("""{"cursor":"","startIndex":-1}""", true)]
    [InlineData("""{"cursor":"","startIndex":1,"count":0}""", false)]
    [InlineData("""{"cursor":"","startIndex":1,"count":0}""", true)]
    public async Task Search_BothSelectorsWithoutAPreference_Returns400WithoutScimType(
        string request,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimSearchOptions(), cancellationToken);

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            post,
            ScimCursorRequests.Json(request),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, null);
        Assert.Equal("Conflicting pagination selectors.", ScimCursorRequests.Text(answer.Body, "detail"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_BothSelectorsUnderCursorPreference_ReturnsTheFirstCursorPage(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(Prefer(ScimPaginationMethod.Cursor), cancellationToken);

        // Act
        var (status, page) = await ScimCursorRequests.SearchAsync(host, post, Mixed(2), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["alice"], ScimCursorRequests.Values(page));
        Assert.NotNull(ScimCursorRequests.Text(page, "nextCursor"));
    }

    [Theory]
    [InlineData(2, "bob", false)]
    [InlineData(2, "bob", true)]
    [InlineData(0, "alice", false)]
    [InlineData(0, "alice", true)]
    [InlineData(-1, "alice", false)]
    [InlineData(-1, "alice", true)]
    public async Task Search_BothSelectorsUnderOffsetPreference_ReturnsTheIndexPage(
        int startIndex,
        string expected,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(Prefer(ScimPaginationMethod.Offset), cancellationToken);

        // Act
        var (status, page) = await ScimCursorRequests.SearchAsync(host, post, Mixed(startIndex), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([expected], ScimCursorRequests.Values(page));
        Assert.Null(ScimCursorRequests.Text(page, "nextCursor"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_ContinuationUnderCursorPreferenceWithTheSameStartIndex_WalksBothWays(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(Prefer(ScimPaginationMethod.Cursor), cancellationToken);
        var first = await ScimCursorRequests.PageAsync(host, post, Mixed(2), cancellationToken);

        // Act
        var second = await ScimCursorRequests.PageAsync(
            host,
            post,
            ScimCursorRequests.With(Mixed(2), ScimCursorRequests.Next(first)),
            cancellationToken);

        var back = await ScimCursorRequests.PageAsync(
            host,
            post,
            ScimCursorRequests.With(Mixed(2), ScimCursorRequests.Previous(second)),
            cancellationToken);

        // Assert
        Assert.Equal(["bob"], ScimCursorRequests.Values(second));
        Assert.Equal(["alice"], ScimCursorRequests.Values(back));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(null, false)]
    [InlineData(null, true)]
    public async Task Search_ContinuationWithAnotherOrNoStartIndex_Returns400InvalidCursor(
        int? startIndex,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(Prefer(ScimPaginationMethod.Cursor), cancellationToken);
        var first = await ScimCursorRequests.PageAsync(host, post, Mixed(2), cancellationToken);
        var next = ScimCursorRequests.With(Mixed(2), ScimCursorRequests.Next(first));
        if (startIndex is { } changed)
        {
            next["startIndex"] = changed;
        }
        else
        {
            next.Remove("startIndex");
        }

        // Act
        var answer = await ScimCursorRequests.SearchAsync(host, post, next, cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCursor");
    }

    [Theory]
    [InlineData("""{"cursor":"secret-cursor"}""", false)]
    [InlineData("""{"cursor":"secret-cursor"}""", true)]
    [InlineData("""{"startIndex":1}""", false)]
    [InlineData("""{"startIndex":1}""", true)]
    public async Task Search_MethodTheCallerMayNotUse_Returns400WithoutScimTypeOrTheCursor(
        string request,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var parameters = ScimCursorRequests.Json(request);
        var cursor = parameters.ContainsKey("cursor");
        await using var host = await StartAsync(
            new ScimSearchOptions
            {
                AllowCursor = !cursor,
                AllowOffset = cursor,
            },
            cancellationToken);

        // Act
        var answer = await ScimCursorRequests.SearchAsync(host, post, parameters, cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, null);
        Assert.Equal("The requested pagination method is unavailable.", ScimCursorRequests.Text(answer.Body, "detail"));
    }

    [Fact]
    public async Task PostSearch_FirstCursorPageAboveTheMaximum_Returns400InvalidCount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(Limited(), cancellationToken);

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            host,
            true,
            ScimCursorRequests.Json("""{"cursor":"","count":3}"""),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCount");
    }

    [Fact]
    public async Task PostSearch_IndexPageAboveTheMaximum_ReturnsTheMaximum()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(Limited(), cancellationToken);

        // Act
        var (status, page) = await ScimCursorRequests.SearchAsync(
            host,
            true,
            ScimCursorRequests.Json("""{"startIndex":1,"count":3,"sortBy":"userName"}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["alice", "bob"], ScimCursorRequests.Values(page));
    }

    private static ScimSearchOptions Limited() => new()
    {
        DefaultPageSize = 2,
        MaximumPageSize = 2,
    };

    private static ScimSearchOptions Prefer(
        ScimPaginationMethod method
    ) => new() { MixedMethodPreference = method };

    private static JsonObject Mixed(
        int startIndex
    ) => new()
    {
        ["cursor"] = "",
        ["startIndex"] = startIndex,
        ["count"] = 1,
        ["sortBy"] = "userName",
    };

    private static Task<ScimProviderTestHost> StartAsync(
        ScimSearchOptions options,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.StartAsync(
        new ScimProviderTestPolicy { SearchGrant = new ScimSearchGrant(null, "selectors", options) },
        cancellationToken,
        "alice",
        "bob",
        "carol");
}
