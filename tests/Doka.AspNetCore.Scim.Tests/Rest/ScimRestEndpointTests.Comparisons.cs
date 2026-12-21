namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Patch_WeakIfMatchOfTheCurrentTag_Returns412AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            ifMatch: "W/" + current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        Assert.Equal(
            "Alice",
            (await host.ReadScimAsync("/Users/" + id, cancellationToken))
            .GetProperty("displayName")
            .GetString());
    }

    [Fact]
    public async Task Patch_IfMatchListWithTheCurrentTag_ChangesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            ifMatch: "\"other\", " + current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Renamed",
            answer
                .Body
                .GetProperty("display")
                .GetString());
    }

    [Fact]
    public async Task Get_WeakIfNoneMatchInAListWithTheCurrentTag_Returns304()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            ifNoneMatch: "\"other\", W/" + current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, answer.Status);
        Assert.Empty(answer.Text);
    }

    [Fact]
    public async Task Head_IfNoneMatchWithTheCurrentTag_Returns304()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Head,
            "/users/P-1",
            cancellationToken,
            ifNoneMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, answer.Status);
        Assert.Equal(current.EntityTag, answer.EntityTag);
    }

    [Fact]
    public async Task Get_IfNoneMatchOfAnotherTag_ReturnsTheRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken, ifNoneMatch: "\"other\"");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "P-1",
            answer
                .Body
                .GetProperty("personnelNumber")
                .GetString());
    }

    [Fact]
    public async Task Get_KeyOfNoUserWithAnIfMatch_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-9", cancellationToken, ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
    }

    [Fact]
    public async Task Options_WithAStaleIfMatch_Returns204()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Options, "/users/P-1", cancellationToken, ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, answer.Status);
        Assert.Equal(RecordMethods, answer.Headers["Allow"]);
    }

    [Fact]
    public async Task Get_StaleIfMatchWithIfNoneMatchOfTheCurrentTag_Returns412()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            ifMatch: "\"stale\"",
            ifNoneMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
    }

    [Fact]
    public async Task Get_IfUnmodifiedSinceBeforeTheChangeWithIfNoneMatchOfTheCurrentTag_Returns412()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            ifNoneMatch: current.EntityTag,
            headers: new Dictionary<string, string> { ["If-Unmodified-Since"] = BeforeTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
    }

    [Fact]
    public async Task Post_NewKey_AnswersWithTheTagThatGetReturns()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-9", cancellationToken);
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.NotNull(answer.EntityTag);
        Assert.Equal(read.EntityTag, answer.EntityTag);
    }
}
