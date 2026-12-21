using System.IO;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string RecordMethods = "GET, HEAD, PUT, PATCH, DELETE, OPTIONS";
    private const string CreationMethods = "PUT, POST, OPTIONS";
    private const string ContentRange = "Content-Range";

    [Fact]
    public async Task Put_KeyOfOneUser_AnswersWithoutAnEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedAlice);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Null(answer.EntityTag);
    }

    [Fact]
    public async Task Put_KeyOfNoUser_CreatesTheUserWithoutAnEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-9", cancellationToken, Grace);

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Null(answer.EntityTag);
    }

    [Fact]
    public async Task Patch_KeyOfOneUser_AnswersWithTheTagThatGetReturns()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename);

        // Assert
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.NotNull(answer.EntityTag);
        Assert.Equal(read.EntityTag, answer.EntityTag);
    }

    [Fact]
    public async Task Options_KeyOfOneUser_Returns204WithTheGrantedMethodsAndAcceptPatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Options, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, answer.Status);
        Assert.Equal(RecordMethods, answer.Headers["Allow"]);
        Assert.Equal("application/merge-patch+json", answer.Headers["Accept-Patch"]);
        Assert.Empty(answer.Text);
    }

    [Fact]
    public async Task Options_UserWithoutThePatchGrant_ListsNeitherPatchNorAcceptPatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        policy.DeniedOperations.Add(ScimProvisioningOperation.Patch);
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Options, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, answer.Status);
        Assert.Equal("GET, HEAD, PUT, DELETE, OPTIONS", answer.Headers["Allow"]);
        Assert.False(answer.Headers.ContainsKey("Accept-Patch"));
    }

    [Fact]
    public async Task Options_KeyOfNoUser_ListsTheCreatingMethodsWithoutAcceptPatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Options, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, answer.Status);
        Assert.Equal(CreationMethods, answer.Headers["Allow"]);
        Assert.False(answer.Headers.ContainsKey("Accept-Patch"));
    }

    [Fact]
    public async Task Head_KeyOfOneUser_ReturnsTheFieldsOfGetWithoutABody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Head, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("application/json", answer.MediaType);
        Assert.Equal(read.EntityTag, answer.EntityTag);
        Assert.NotEmpty(read.Text);
        Assert.Equal(read.Headers["Content-Length"], answer.Headers["Content-Length"]);

        Assert.Empty(answer.Text);
    }

    [Fact]
    public async Task Head_KeyOfOneUser_WritesNoBodyBytesToTheResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var written = new long[1];

        // WHY: Kestrel drops a body written for HEAD, so only a capture inside the endpoint sees the writes.
        var policy = new ScimProviderTestPolicy
        {
            EndpointConvention = endpoint =>
            {
                if (endpoint.RequestDelegate is not { } inner)
                {
                    return;
                }

                endpoint.RequestDelegate = async http =>
                {
                    var original = http.Response.Body;
                    await using var capture = new MemoryStream();
                    http.Response.Body = capture;
                    try
                    {
                        await inner(http);
                    }
                    finally
                    {
                        http.Response.Body = original;
                    }

                    Interlocked.Add(ref written[0], capture.Length);
                    capture.Position = 0;
                    await capture.CopyToAsync(original, http.RequestAborted);
                };
            },
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var before = Interlocked.Read(ref written[0]);

        // Act
        var answer = await host.SendAsync(HttpMethod.Head, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(before, Interlocked.Read(ref written[0]));
    }

    [Fact]
    public async Task Head_KeyOfNoUser_Returns404WithoutABody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Head, "/users/P-9", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Empty(answer.Text);
    }

    [Fact]
    public async Task Put_WithContentRange_Returns400AndKeepsTheUser()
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
            headers: new Dictionary<string, string> { [ContentRange] = "bytes 0-9/100" });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Put_WithContentRangeForAKeyOfNoUser_Returns400AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-9",
            cancellationToken,
            Grace,
            headers: new Dictionary<string, string> { [ContentRange] = "bytes 0-9/100" });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }
}
