using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Patch_WithoutAuthentication_Returns401AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            authenticated: false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [InlineData("OPTIONS")]
    [InlineData("TRACE")]
    public async Task Send_MethodListOfACallerWhoMayNotSearchForTheKey_Returns404LikeGet(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        policy.DeniedOperations.Add(ScimProvisioningOperation.Search);
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, read.Status);
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.False(answer.Headers.ContainsKey("Allow"));
    }

    [Theory]
    [InlineData("OPTIONS", HttpStatusCode.NoContent)]
    [InlineData("TRACE", HttpStatusCode.MethodNotAllowed)]
    public async Task Send_MethodListOfACallerWithoutTheReadGrant_ListsOnlyTheMethodsThatCallerMayApply(
        string method,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        policy.DeniedOperations.Add(ScimProvisioningOperation.Read);

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(expected, answer.Status);
        Assert.Equal("PUT, PATCH, DELETE, OPTIONS", answer.Headers["Allow"]);
    }
}
