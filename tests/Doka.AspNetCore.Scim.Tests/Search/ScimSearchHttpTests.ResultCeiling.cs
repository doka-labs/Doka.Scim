using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on POST searches at the authorized result ceiling.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("Users/.search", "userName pr")]
    [InlineData("Users/.search", null)]
    [InlineData(".search", "userName pr")]
    public async Task PostSearch_MatchesOverTheAuthorizedCeiling_IsRejectedAsTooManyWithoutResources(
        string target,
        string? filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b");
        var request = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 1,
        };

        if (filter is not null)
        {
            request["filter"] = filter;
        }

        // Act
        using var response = await SendAsync(target, "bounded", request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await BodyAsync(response, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            (string?)Assert.Single(
                error["schemas"]
                    ?.AsArray()
                ?? []));

        Assert.Equal("400", (string?)error["status"]);
        Assert.Equal("tooMany", (string?)error["scimType"]);
        Assert.Equal(
            "The search exceeds the permitted result set. Supply a narrower filter.",
            (string?)error["detail"]);

        Assert.False(error.ContainsKey("Resources"));
    }

    [Theory]
    [InlineData("Users/.search")]
    [InlineData(".search")]
    public async Task PostSearch_MatchesExactlyTheAuthorizedCeiling_ReturnsTheMatch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b");
        var request = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = "userName eq \"a\"",
            ["count"] = 1,
        };

        // Act
        using var response = await SendAsync(target, "bounded", request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await BodyAsync(response, cancellationToken);
        Assert.Equal(1, (int?)page["totalResults"]);
        Assert.Equal(
            "a",
            (string?)Assert
                .Single(
                    page["Resources"]
                        ?.AsArray()
                    ?? [])?["userName"]);
    }
}
