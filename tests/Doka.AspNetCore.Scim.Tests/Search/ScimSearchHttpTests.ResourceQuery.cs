namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on query parameters sent to a single resource object.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("filter=userName%20eq%20%22other%22")]
    [InlineData("FILTER=userName%20pr")]
    [InlineData("sortBy=userName")]
    [InlineData("sortOrder=descending")]
    [InlineData("startIndex=2")]
    [InlineData("count=0")]
    [InlineData("cursor=")]
    public async Task Read_ResourceWithAQueryParameter_Returns501WithoutTheResource(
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
            HttpMethod.Get,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, refused.StatusCode);
        var error = await BodyAsync(refused, cancellationToken);
        Assert.Equal("501", (string?)error["status"]);
        Assert.False(error.ContainsKey("scimType"));
        Assert.False(error.ContainsKey("userName"));
    }

    [Fact]
    public async Task Head_ResourceWithAQueryParameter_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = await CreateAndReadMountedUserAsync(cancellationToken);
        var id = Assert
            .IsType<JsonNode>(user["id"], exactMatch: false)
            .GetValue<string>();

        // Act
        using var refused = await SendAsync(
            "Users/" + id + "?filter=userName%20pr",
            "alice",
            null,
            HttpMethod.Head,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, refused.StatusCode);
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
