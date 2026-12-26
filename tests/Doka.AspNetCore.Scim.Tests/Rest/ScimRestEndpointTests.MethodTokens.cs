namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("/users/P-1", "delete")]
    [InlineData("/users/P-1", "Delete")]
    [InlineData("/users/P-1", "get")]
    [InlineData("/users/P-1", "head")]
    [InlineData("/users/P-1", "options")]
    [InlineData("/users", "delete")]
    [InlineData("/users", "get")]
    [InlineData("/users", "head")]
    [InlineData("/users", "options")]
    public async Task SendRequest_MethodNotInUppercaseOnTheWire_Returns501ProblemAndKeepsTheUser(
        string path,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var (status, body) = await host.SendRawAsync(method, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, status);
        Assert.Equal(
            501,
            body
                .GetProperty("status")
                .GetInt32());

        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Theory]
    [InlineData("/users/P-1")]
    [InlineData("/users/P-9")]
    [InlineData("/users")]
    public async Task SendRequest_UnknownMethod_Returns501ProblemWithoutAllow(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(new HttpMethod("UNKNOWN"), path, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.NotImplemented, "application/problem+json"), (answer.Status, answer.MediaType));

        Assert.False(answer.Headers.ContainsKey("Allow"));
    }

    [Fact]
    public async Task Trace_List_Returns405ProblemNamingTheMethodsOfTheCollection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Trace, "/users", cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.MethodNotAllowed, "GET, HEAD, OPTIONS"), (answer.Status, answer.Headers["Allow"]));
    }
}
