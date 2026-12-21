using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimQueryResponseTests
{
    [Theory]
    [InlineData("/Users", "filter=title%20pr", """ "filter":"title pr" """)]
    [InlineData("/Users", "filter=userName%20eq%20%22nobody%22", """ "filter":"userName eq \"nobody\"" """)]
    [InlineData("/Users", "sortBy=userName", """ "sortBy":"userName" """)]
    [InlineData("/Users", "sortBy=userName&sortOrder=descending", """ "sortBy":"userName","sortOrder":"descending" """)]
    [InlineData("/Users", "sortBy=userName&startIndex=2", """ "sortBy":"userName","startIndex":2 """)]
    [InlineData("/Users", "sortBy=userName&startIndex=1&count=2", """ "sortBy":"userName","startIndex":1,"count":2 """)]
    [InlineData("/Users", "sortBy=userName&attributes=title", """ "sortBy":"userName","attributes":["title"] """)]
    [InlineData(
        "/Users",
        "sortBy=userName&excludedAttributes=displayName,title",
        """ "sortBy":"userName","excludedAttributes":["displayName","title"] """)]
    [InlineData("", "sortBy=userName&filter=title%20pr", """ "sortBy":"userName","filter":"title pr" """)]
    public async Task PostSearch_MembersOfTheGetQuery_ReturnsTheSameQueryResponse(
        string collection,
        string query,
        string members
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var body = $$"""{"schemas":["{{ScimTestExchange.SearchSchema}}"],{{members.Trim()}}}""";
        var expected = await host.ReadAsync(
            HttpMethod.Get,
            collection + "?" + query,
            HttpStatusCode.OK,
            cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Post,
            collection + "/.search",
            cancellationToken,
            body);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.True(JsonElement.DeepEquals(expected, page), page.GetRawText());
    }

    [Fact]
    public async Task PostSearch_ProjectionMembers_ReturnOnlySelectedOrRemainingAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var selected = Body(""" "filter":"userName eq \"anna\"","attributes":["title"] """);
        var excluded = Body(""" "filter":"userName eq \"anna\"","excludedAttributes":["title","id"] """);

        // Act
        var (narrowStatus, narrow) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search",
            cancellationToken,
            selected);

        var (wideStatus, wide) = await host.AnswerAsync(HttpMethod.Post, "/Users/.search", cancellationToken, excluded);

        // Assert
        Assert.Equal(HttpStatusCode.OK, narrowStatus);
        Assert.Equal(HttpStatusCode.OK, wideStatus);
        var only = Assert.Single(
            narrow
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "Engineer",
            only
                .GetProperty("title")
                .GetString());

        Assert.True(only.TryGetProperty("id", out _));
        Assert.False(only.TryGetProperty("userName", out _));
        var rest = Assert.Single(
            wide
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.False(rest.TryGetProperty("title", out _));
        Assert.True(rest.TryGetProperty("id", out _));
        Assert.Equal(
            "anna",
            rest
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData("[]", "Expected a SCIM SearchRequest.")]
    [InlineData("""{"filter":"title pr"}""", "Missing SearchRequest schema.")]
    [InlineData(
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:ListResponse"],"filter":"title pr"}""",
        "Invalid SearchRequest schema.")]
    [InlineData(
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"attributes":"title"}""",
        "Invalid SearchRequest field type.")]
    [InlineData(
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"excludedAttributes":"title"}""",
        "Invalid SearchRequest field type.")]
    [InlineData(
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"startIndex":"1"}""",
        "Invalid SearchRequest field type.")]
    public async Task PostSearch_RequestOutsideTheSearchRequestShape_Returns400InvalidSyntax(
        string body,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users/.search", cancellationToken, body);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", "invalidSyntax", detail);
    }

    [Theory]
    [InlineData(""" "filter":"title regex \"Lead\"" """, "invalidFilter", "The search filter is invalid.")]
    [InlineData(
        """ "sortBy":"name..givenName" """,
        "invalidFilter",
        "The search path is unavailable for this resource type.")]
    [InlineData(""" "sortOrder":"sideways" """, null, "The requested sort order is invalid.")]
    public async Task PostSearch_InvalidFilterSortByOrSortOrderMember_Returns400(
        string members,
        string? scimType,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users/.search", cancellationToken, Body(members));

        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", scimType, detail);
    }

    private static string Body(
        string members
    ) => $$"""{"schemas":["{{ScimTestExchange.SearchSchema}}"],{{members.Trim()}}}""";
}
