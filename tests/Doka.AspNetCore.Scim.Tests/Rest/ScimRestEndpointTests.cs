namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string AliceUser = """
        ,"externalId":"P-1","displayName":"Alice","name":{"givenName":"Alice","familyName":"Smith"},
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"Sales"}
        """;

    [Fact]
    public async Task Get_KeyOfOneUser_ReturnsTheRecordInTheCustomerFormat()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("application/json", answer.MediaType);
        Assert.Equal(
            "P-1",
            answer
                .Body
                .GetProperty("personnelNumber")
                .GetString());

        Assert.Equal(
            "alice",
            answer
                .Body
                .GetProperty("login")
                .GetString());

        Assert.Equal(
            "Alice",
            answer
                .Body
                .GetProperty("name")
                .GetProperty("first")
                .GetString());

        Assert.Equal(
            "Smith",
            answer
                .Body
                .GetProperty("name")
                .GetProperty("last")
                .GetString());

        Assert.Equal(
            "Sales",
            answer
                .Body
                .GetProperty("department")
                .GetString());

        Assert.False(answer.Body.TryGetProperty("id", out _));
        Assert.False(answer.Body.TryGetProperty("schemas", out _));
    }

    [Fact]
    public async Task Get_KeyOfNoUser_Returns404Problem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-2", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            404,
            answer
                .Body
                .GetProperty("status")
                .GetInt32());
    }

    [Fact]
    public async Task Delete_KeyOfOneUser_RemovesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Delete, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, answer.Status);
        Assert.Empty(answer.Text);
        var (status, _) = await host.Scim.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task Delete_KeyOfNoUser_Returns404AndKeepsTheOthers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Delete, "/users/P-2", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());
    }
}
