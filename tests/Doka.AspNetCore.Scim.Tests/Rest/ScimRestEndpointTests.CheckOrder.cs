namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("PUT", ReplacedAlice)]
    [InlineData("PATCH", Rename)]
    public async Task Write_UnsupportedContentCodingWithAStaleIfMatch_Returns415BeforeTheConditions(
        string method,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-1",
            cancellationToken,
            body,
            ifMatch: "\"stale\"",
            headers: new Dictionary<string, string> { ["Content-Encoding"] = "compress" });

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, answer.Status);
        Assert.Equal("br, deflate, gzip", answer.Headers["Accept-Encoding"]);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal("Alice", Text(user, "displayName"));
    }

    [Theory]
    [InlineData("PATCH", Rename, HttpStatusCode.OK, "Renamed")]
    [InlineData("DELETE", "", HttpStatusCode.NoContent, null)]
    public async Task Write_ContentRangeOnAMethodWithoutPartialContent_IgnoresTheField(
        string method,
        string body,
        HttpStatusCode expected,
        string? remaining
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-1",
            cancellationToken,
            body,
            headers: new Dictionary<string, string> { [ContentRange] = "bytes 0-9/100" });

        // Assert
        Assert.Equal(expected, answer.Status);
        var user = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(remaining, Text(user.Body, "display"));
    }

    [Fact]
    public async Task Post_UnsupportedContentCodingWithAFailedIfMatch_Returns415AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            cancellationToken,
            Grace,
            null,
            "\"k-1\"",
            ifMatch: "*",
            headers: new Dictionary<string, string> { ["Content-Encoding"] = "compress" });

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, answer.Status);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Theory]
    [InlineData(null, "*")]
    [InlineData("\"stale\"", null)]
    public async Task Post_KeyOfAnExistingUserWithAFailedCondition_Returns409BeforeTheConditions(
        string? ifMatch,
        string? ifNoneMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-1",
            cancellationToken,
            ReplacedAlice,
            null,
            "\"k-1\"",
            ifMatch: ifMatch,
            ifNoneMatch: ifNoneMatch);

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (answer.Status, Text(answer.Body, "scimType")));
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal("Alice", Text(user, "displayName"));
    }
}
