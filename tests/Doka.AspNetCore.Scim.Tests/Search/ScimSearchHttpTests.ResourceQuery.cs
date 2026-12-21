namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on query parameters sent to a single resource object.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("GET", "filter=userName%20eq%20%22other%22")]
    [InlineData("GET", "FILTER=userName%20pr")]
    [InlineData("GET", "sortBy=userName")]
    [InlineData("GET", "sortOrder=descending")]
    [InlineData("GET", "startIndex=2")]
    [InlineData("GET", "count=0")]
    [InlineData("GET", "cursor=")]
    [InlineData("HEAD", "filter=userName%20pr")]
    public async Task Read_ResourceWithAQueryParameter_Returns501WithoutTheResource(
        string method,
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = await CreateAndReadMountedUserAsync(cancellationToken);
        var id = Assert
            .IsType<JsonNode>(user["id"], exactMatch: false)
            .GetValue<string>();

        // Act
        using var refused = await SendAsync(
            "Users/" + id + "?" + query,
            "alice",
            null,
            new HttpMethod(method),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, refused.StatusCode);
        if (method == "GET")
        {
            var error = await BodyAsync(refused, cancellationToken);
            Assert.Equal("501", (string?)error["status"]);
            Assert.False(error.ContainsKey("scimType"));
            Assert.False(error.ContainsKey("userName"));
        }
    }

    [Theory]
    [InlineData("attributes=userName")]
    [InlineData("excludedAttributes=name")]
    [InlineData("unrecognized=one")]
    public async Task Get_ResourceWithASelectionOrAnUnknownParameter_ReturnsTheResource(
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = await CreateAndReadMountedUserAsync(cancellationToken);
        var id = Assert
            .IsType<JsonNode>(user["id"], exactMatch: false)
            .GetValue<string>();

        // Act
        using var fetched = await SendAsync("Users/" + id + "?" + query, "alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        Assert.Equal("mounted", (string?)(await BodyAsync(fetched, cancellationToken))["userName"]);
    }
}
