using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string Rename = """{"display":"Renamed"}""";

    [Fact]
    public async Task Get_KeyOfOneUser_ReturnsTheEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.StartsWith("\"", answer.EntityTag, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_IfNoneMatchWithTheCurrentTag_Returns304WithoutABody()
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
            ifNoneMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, answer.Status);
        Assert.Empty(answer.Text);
        Assert.Equal(current.EntityTag, answer.EntityTag);
    }

    [Fact]
    public async Task Patch_IfMatchWithTheCurrentTagWhereIfMatchIsRequired_ChangesTheUserAndReturnsTheNewTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy { RequireIfMatch = true });

        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            ifMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Renamed",
            answer
                .Body
                .GetProperty("display")
                .GetString());

        Assert.NotNull(answer.EntityTag);
        Assert.NotEqual(current.EntityTag, answer.EntityTag);
    }

    [Fact]
    public async Task Patch_WithoutIfMatchWhereIfMatchIsRequired_Returns428AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy { RequireIfMatch = true });

        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionRequired, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Put_StaleIfMatch_Returns412AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            ReplacedAlice,
            ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Post_Retry_ReplaysTheEntityTagOfTheCreatedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var first = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.NotNull(first.EntityTag);
        Assert.Equal(first.EntityTag, retry.EntityTag);
    }

    [Fact]
    public async Task Post_FirstAttemptAnsweredWith503_RunsTheRetryAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var creations = 0;
        var policy = new ScimProviderTestPolicy
        {
            BeforeResolve = (operation, _) => operation == ScimProvisioningOperation.Create
                && Interlocked.Increment(ref creations) == 2
                    ? throw new ScimProtocolException(ScimHttpStatusCodes.ServiceUnavailable, null, "Busy.")
                    : Task.CompletedTask,
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var failed = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.Status);
        Assert.Equal(HttpStatusCode.Created, retry.Status);
    }

    [Fact]
    public async Task Post_FirstAttemptFailedWithAnUnexpectedException_RunsTheRetryAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var creations = 0;
        var policy = new ScimProviderTestPolicy
        {
            BeforeResolve = (operation, _) => operation == ScimProvisioningOperation.Create
                && Interlocked.Increment(ref creations) == 2
                    ? throw new InvalidOperationException("Host failure.")
                    : Task.CompletedTask,
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var failed = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed.Status);
        Assert.Equal(HttpStatusCode.Created, retry.Status);
    }
}
