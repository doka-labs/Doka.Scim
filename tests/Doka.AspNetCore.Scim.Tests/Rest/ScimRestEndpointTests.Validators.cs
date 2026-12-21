using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string RenameBob = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"externalId","value":"P-3"}]}
        """;

    [Fact]
    public async Task Get_GroupAfterTheKeyOfAMemberChanged_ReturnsAnotherEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var bob = await CreateTeamOfBobAsync(host, cancellationToken);
        var before = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);
        await host.Scim.ReadAsync(HttpMethod.Patch, "/Users/" + bob, HttpStatusCode.OK, cancellationToken, RenameBob);

        // Act
        var after = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);

        // Assert
        Assert.Equal(
            ["P-3"],
            after
                .Body
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member.GetString())
                .ToArray());

        Assert.NotEqual(before.EntityTag, after.EntityTag);
    }

    [Fact]
    public async Task Patch_GroupWithTheTagFromBeforeAMemberKeyChanged_Returns412AndKeepsTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var bob = await CreateTeamOfBobAsync(host, cancellationToken);
        var before = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);
        await host.Scim.ReadAsync(HttpMethod.Patch, "/Users/" + bob, HttpStatusCode.OK, cancellationToken, RenameBob);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Renamed"}""",
            ifMatch: before.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        var read = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);
        Assert.Equal(
            "Team",
            read
                .Body
                .GetProperty("title")
                .GetString());
    }

    [Fact]
    public async Task Patch_GroupWithTheCurrentTag_ChangesTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var bob = await CreateTeamOfBobAsync(host, cancellationToken);
        await host.Scim.ReadAsync(HttpMethod.Patch, "/Users/" + bob, HttpStatusCode.OK, cancellationToken, RenameBob);
        var current = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Renamed"}""",
            ifMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Renamed",
            answer
                .Body
                .GetProperty("title")
                .GetString());
    }

    [Fact]
    public async Task Patch_UserChangedAfterTheConditionsHeld_Returns412AndKeepsTheOtherChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        var scim = host.Scim;
        var patches = 0;

        // WHY: The second PATCH authorization is the one of the SCIM write, after the REST conditions held.
        policy.BeforeResolve = (operation, token) => operation == ScimProvisioningOperation.Patch
            && Interlocked.Increment(ref patches) == 2
                ? scim.ReadAsync(
                    HttpMethod.Patch,
                    "/Users/" + id,
                    HttpStatusCode.OK,
                    token,
                    """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"replace","path":"displayName","value":"Concurrent"}]}
                    """)
                : Task.CompletedTask;

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            ifMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Concurrent",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Patch_OnlyIfModifiedSinceWhileTheUserChanges_IgnoresTheDateAndChangesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var scim = host.Scim;
        var patches = 0;
        policy.BeforeResolve = (operation, token) => operation == ScimProvisioningOperation.Patch
            && Interlocked.Increment(ref patches) == 2
                ? scim.ReadAsync(
                    HttpMethod.Patch,
                    "/Users/" + id,
                    HttpStatusCode.OK,
                    token,
                    """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"replace","path":"title","value":"Concurrent"}]}
                    """)
                : Task.CompletedTask;

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = AfterTheChange });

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
    public async Task Delete_StaleIfMatch_Returns412AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var before = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Delete,
            "/users/P-1",
            cancellationToken,
            ifMatch: before.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Delete_IfMatchOfTheCurrentRecordTag_RemovesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Delete,
            "/users/P-1",
            cancellationToken,
            ifMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, answer.Status);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Patch_ScimJsonMediaTypeWithAStaleIfMatch_Returns415BeforeTheConditions()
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
            "application/json",
            ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, answer.Status);
    }

    [Fact]
    public async Task Put_ScimJsonMediaTypeWithAStaleIfMatch_Returns415BeforeTheConditions()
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
            ReplacedAlice,
            "application/scim+json",
            ifMatch: "\"stale\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, answer.Status);
    }

    /// <summary>Creates the group G-1 whose one member is the user P-2, and returns the id of that user.</summary>
    private static async Task<string> CreateTeamOfBobAsync(
        ScimRestTestHost host,
        CancellationToken cancellationToken
    )
    {
        var bob = await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-2"]}""");

        return bob;
    }
}
