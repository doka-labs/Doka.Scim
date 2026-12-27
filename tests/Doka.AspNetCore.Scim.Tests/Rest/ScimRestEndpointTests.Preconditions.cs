using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string EmptyPatch = "{}";
    private const string AfterTheChange = "Sun, 01 Jan 2051 00:00:00 GMT";

    [Fact]
    public async Task Patch_EmptyMergePatchWithIfNoneMatchOfTheCurrentTag_Returns412()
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
            EmptyPatch,
            ifNoneMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
    }

    [Fact]
    public async Task Patch_EmptyMergePatchWithIfModifiedSinceAfterTheChange_IgnoresTheDateAndReturnsTheRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            RepresentationLastModified = (_, _) => new DateTimeOffset(
                2050,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero),
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            EmptyPatch,
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = AfterTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Alice",
            answer
                .Body
                .GetProperty("display")
                .GetString());
    }

    [Fact]
    public async Task Get_IfModifiedSinceAfterTheChange_Returns304()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            RepresentationLastModified = (_, _) => new DateTimeOffset(
                2050,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero),
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = AfterTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, answer.Status);
    }

    [Fact]
    public async Task Get_IfModifiedSinceEqualToTheChange_Returns304()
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
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = "Sat, 01 Jan 2050 00:00:00 GMT" });

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, answer.Status);
        Assert.Empty(answer.Text);
        Assert.Null(answer.MediaType);
        Assert.Equal(
            (current.EntityTag, current.Headers["Cache-Control"], false),
            (answer.EntityTag, answer.Headers["Cache-Control"], answer.Headers.ContainsKey(LastModifiedField)));
    }

    [Fact]
    public async Task Patch_EmptyMergePatchWithoutIfMatchWhereIfMatchIsRequired_Returns428()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy { RequireIfMatch = true });

        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, EmptyPatch);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionRequired, answer.Status);
    }

    [Fact]
    public async Task Patch_EmptyMergePatchWithIfMatchOfTheCurrentTag_ReturnsTheRecordAndItsTag()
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
            EmptyPatch,
            ifMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(current.EntityTag, answer.EntityTag);
    }

    [Fact]
    public async Task Put_IfMatchWildcardForAKeyOfNoUser_Returns412AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-9", cancellationToken, Grace, ifMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_IfMatchWildcardForAKeyOfNoUser_Returns412AndCreatesNothing()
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
            ifMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Put_IfMatchWildcardForAnExistingUser_ReplacesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedAlice, ifMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
    }

    [Fact]
    public async Task Put_IfNoneMatchWildcardForAKeyOfNoUser_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-9", cancellationToken, Grace, ifNoneMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_IfNoneMatchWildcardForAKeyOfNoUser_CreatesTheUser()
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
            ifNoneMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Put_IfNoneMatchWildcardForAnExistingUser_Returns412AndKeepsTheUser()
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
            ifNoneMatch: "*");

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
    public async Task Put_StaleIfMatchWithAKeyFieldNamingAnotherKey_Returns412BeforeCheckingTheBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"personnelNumber":"P-2","login":"alice"}""",
            ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
    }

    [Fact]
    public async Task Patch_StaleIfMatchWithABodyThatIsNoObject_Returns412BeforeCheckingTheBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            "[]",
            ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
    }

    [Fact]
    public async Task Patch_StaleIfMatchWithAMemberKeyOfNoUser_Returns412BeforeResolvingTheMembers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-1"]}""");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/groups/G-1",
            cancellationToken,
            """{"members":["P-9"]}""",
            ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
    }
}
