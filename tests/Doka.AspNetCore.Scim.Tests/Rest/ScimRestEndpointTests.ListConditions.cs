using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task List_IfNoneMatchWildcard_Returns304WithoutABody(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), "/users", cancellationToken, ifNoneMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, answer.Status);
        Assert.Empty(answer.Text);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task List_IfMatchOfATag_Returns412(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), "/users", cancellationToken, ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(
            (HttpStatusCode.PreconditionFailed, "application/problem+json"),
            (answer.Status, answer.MediaType));
    }

    [Fact]
    public async Task List_FailedIfMatchWithIfNoneMatchWildcard_Returns412BeforeIfNoneMatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users",
            cancellationToken,
            ifMatch: "\"stale\"",
            ifNoneMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
    }

    [Theory]
    [InlineData("*", null)]
    [InlineData(null, "\"other\"")]
    public async Task List_ConditionThatHolds_ReturnsTheRecords(
        string? ifMatch,
        string? ifNoneMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users",
            cancellationToken,
            ifMatch: ifMatch,
            ifNoneMatch: ifNoneMatch);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            1,
            answer
                .Body
                .GetProperty("records")
                .GetArrayLength());
    }

    [Fact]
    public async Task List_InvalidQueryWithAFailedIfMatch_Returns400BeforeTheConditions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?unknown=1", cancellationToken, ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
    }

    [Fact]
    public async Task List_CallerWithoutTheSearchGrantWithAFailedIfMatch_Returns404BeforeTheConditions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        policy.DeniedOperations.Add(ScimProvisioningOperation.Search);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users", cancellationToken, ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
    }

    [Fact]
    public async Task List_CursorAfterAFailedIfMatch_StillReturnsItsPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        var first = await host.SendAsync(HttpMethod.Get, "/users?sortBy=login&count=1&cursor=", cancellationToken);
        var cursor = Text(first.Body, "nextCursor") ?? throw new InvalidOperationException("No next page.");
        var next = "/users?sortBy=login&count=1&cursor=" + Uri.EscapeDataString(cursor);
        var failed = await host.SendAsync(HttpMethod.Get, next, cancellationToken, ifMatch: "\"stale\"");

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, next, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, failed.Status);
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var record = Assert.Single(
            answer
                .Body
                .GetProperty("records")
                .EnumerateArray());

        Assert.Equal("bob", Text(record, "login"));
    }

    [Fact]
    public async Task Options_ListWithAFailedIfMatch_IgnoresTheCondition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Options, "/users", cancellationToken, ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, answer.Status);
    }
}
