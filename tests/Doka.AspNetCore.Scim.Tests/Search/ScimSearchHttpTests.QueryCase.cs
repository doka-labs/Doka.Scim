using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on how a cursor binds the case, the order and the decoding of unknown query parameters.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const string CaseDistinctQuery = "count=1&x=a&X=b&tag=a+b&tag=a%2Bb";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_ContinuationWithTheOriginalUnknownQueryParameters_ReturnsTheNextResource(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = await ArrangeCaseDistinctQueryAsync(post, cancellationToken);

        // Act
        var next = await QueryCasePageAsync(post, CaseDistinctQuery + first.Cursor, cancellationToken);

        // Assert
        Assert.NotEqual(first.Id, (string?)next["Resources"]?[0]?["id"]);
    }

    [Theory]
    [InlineData(false, "x=a&x=b")]
    [InlineData(true, "x=a&x=b")]
    [InlineData(false, "X=a&X=b")]
    [InlineData(true, "X=a&X=b")]
    public async Task Search_ContinuationMergingCaseDistinctQueryNames_IsRejectedAsInvalidCursor(
        bool post,
        string mergedPair
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = await ArrangeCaseDistinctQueryAsync(post, cancellationToken);

        // Act
        using var merged = await SendQueryCaseAsync(
            post,
            "count=1&" + mergedPair + "&tag=a+b&tag=a%2Bb" + first.Cursor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, merged.StatusCode);
        Assert.Equal("invalidCursor", (string?)(await BodyAsync(merged, cancellationToken))["scimType"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_ContinuationWithReorderedAndRespelledQueryParameters_ReturnsTheSameNextResource(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = await ArrangeCaseDistinctQueryAsync(post, cancellationToken);
        var next = await QueryCasePageAsync(post, CaseDistinctQuery + first.Cursor, cancellationToken);
        var expected = (string?)next["Resources"]?[0]?["id"];

        // Act
        var reordered = await QueryCasePageAsync(
            post,
            "tag=a%20b&%58=b&COUNT=1&tag=a%2bb&%78=a" + first.Cursor,
            cancellationToken);

        // Assert
        Assert.Equal(expected, (string?)reordered["Resources"]?[0]?["id"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_ContinuationWithAValueEncodedTwice_IsRejectedAsInvalidCursor(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = await ArrangeCaseDistinctQueryAsync(post, cancellationToken);

        // Act
        using var changedValue = await SendQueryCaseAsync(
            post,
            "count=1&x=a&X=b&tag=a+b&tag=a%252Bb" + first.Cursor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, changedValue.StatusCode);
        Assert.Equal("invalidCursor", (string?)(await BodyAsync(changedValue, cancellationToken))["scimType"]);
    }

    /// <summary>Creates two users and reads the first page under case-distinct unknown query parameters.</summary>
    private async Task<QueryCaseCursor> ArrangeCaseDistinctQueryAsync(
        bool post,
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        var page = await QueryCasePageAsync(post, CaseDistinctQuery, cancellationToken);

        return new QueryCaseCursor("&cursor=" + CursorOf(page, "nextCursor"), (string?)page["Resources"]?[0]?["id"]);
    }

    private Task<HttpResponseMessage> SendQueryCaseAsync(
        bool post,
        string query,
        CancellationToken cancellationToken
    ) => SendAsync(
        (post
            ? "Users/.search?"
            : "Users?")
        + query,
        "alice",
        post
            ? new JsonObject { ["schemas"] = new JsonArray(SearchSchema) }
            : null,
        cancellationToken);

    private async Task<JsonObject> QueryCasePageAsync(
        bool post,
        string query,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendQueryCaseAsync(post, query, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }

    /// <summary>The cursor suffix of the first page and the id of its resource.</summary>
    private sealed record QueryCaseCursor(
        string Cursor,
        string? Id
    );
}
