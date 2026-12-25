using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string ContentLanguage = "Content-Language";
    private const string OtherClient = "other-rest-client";

    [Fact]
    public async Task Patch_BodyThatIsNoJson_Returns400AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, """{"display":""");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            "Alice",
            (await host.ReadScimAsync("/Users/" + id, cancellationToken))
            .GetProperty("displayName")
            .GetString());
    }

    [Fact]
    public async Task Patch_BodyAboveTheLimit_Returns413AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var body = "{\"display\":\"" + new string('x', 1024 * 1024) + "\"}";

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, answer.Status);
        Assert.Equal(
            "Alice",
            (await host.ReadScimAsync("/Users/" + id, cancellationToken))
            .GetProperty("displayName")
            .GetString());
    }

    [Fact]
    public async Task Patch_ValidFieldAndAFieldThatFailsTheSchema_Returns422AndChangesNothing()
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
            """{"display":"Changed","login":7}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task Patch_FieldTheRecordLacks_AddsIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace"}""");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-7",
            cancellationToken,
            """{"department":"Ops"}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);
        Assert.Equal(
            "Ops",
            read
                .Body
                .GetProperty("department")
                .GetString());

        Assert.Equal(
            "grace",
            read
                .Body
                .GetProperty("login")
                .GetString());
    }

    [Fact]
    public async Task Patch_WithContentLanguage_ChangesTheRecordWithoutTheField()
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
            Rename,
            headers: new Dictionary<string, string> { [ContentLanguage] = "de" });

        // Assert
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Renamed",
            read
                .Body
                .GetProperty("display")
                .GetString());

        Assert.Equal(answer.Text, read.Text);
        Assert.False(answer.Headers.ContainsKey(ContentLanguage));
        Assert.False(read.Headers.ContainsKey(ContentLanguage));
    }

    [Fact]
    public async Task Put_WithUnrecognizedHeaderFields_StoresOnlyTheRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-7",
            cancellationToken,
            """{"login":"grace"}""",
            headers: new Dictionary<string, string>
            {
                ["X-Department"] = "Ops",
                [ContentLanguage] = "de",
            });

        // Assert
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(
            ["login", "personnelNumber"],
            read
                .Body
                .EnumerateObject()
                .Select(member => member.Name)
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.False(read.Headers.ContainsKey(ContentLanguage));
        Assert.False(read.Headers.ContainsKey("X-Department"));
    }

    [Fact]
    public async Task Post_SameBodyWithAnotherKey_RunsTheRequestAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-2\"");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Equal(
            "uniqueness",
            answer
                .Body
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task Post_KeyThatDiffersOnlyInCase_IsAnotherKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-8",
            cancellationToken,
            """{"login":"bea"}""",
            null,
            "\"K-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(2, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_SameKeyForAnotherRecordKey_Returns422AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-8", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_SameKeyWithADifferentBodyRetried_Returns422Again()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        const string mallory = """{"login":"mallory"}""";
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");
        var first = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, mallory, null, "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, mallory, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, first.Status);
        Assert.Equal(HttpStatusCode.UnprocessableContent, retry.Status);
        Assert.Equal(
            IdempotencyType + "reused",
            retry
                .Body
                .GetProperty("type")
                .GetString());

        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_SameKeyFromAnotherClient_IsAnotherKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ChannelOf = caller => caller.Identity?.Name == OtherClient
                ? ScimRestTestHost.RestChannel
                : null,
            Connection = caller => (ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId,
                caller.Identity?.Name ?? "client"),
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-8",
            cancellationToken,
            """{"login":"bea"}""",
            null,
            "\"k-1\"",
            false,
            headers: new Dictionary<string, string> { ["Authorization"] = "Bearer " + OtherClient });

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(2, await host.CountScimUsersAsync(cancellationToken));
        Assert.Equal(
            "bea",
            answer
                .Body
                .GetProperty("login")
                .GetString());
    }
}
