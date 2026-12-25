namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Get_KeyThatMatchesSeveralUsers_Returns409ProblemWithoutARecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var channel = ScimRestTestHost.Channel(new ScimFilterPath(null, "displayName", null));
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: channel);
        await host.CreateScimUserAsync("alice", cancellationToken, ""","displayName":"Twin" """);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","displayName":"Twin" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/Twin", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            ("ambiguous-key", "The key matches several records."),
            (Text(answer.Body, "code"), Text(answer.Body, "detail")));

        Assert.False(answer.Body.TryGetProperty("login", out _));
    }

    [Fact]
    public async Task Put_KeyThatMatchesSeveralUsers_Returns409AndChangesNeither()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var channel = ScimRestTestHost.Channel(new ScimFilterPath(null, "displayName", null));
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: channel);
        var alice = await host.CreateScimUserAsync("alice", cancellationToken, ""","displayName":"Twin" """);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","displayName":"Twin" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/Twin", cancellationToken, """{"login":"carol"}""");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + alice, cancellationToken);
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());

        Assert.Equal(2, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Get_KeyWithAQuoteAndABackslash_SelectsOnlyTheUserWithThatExactKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, ""","externalId":"P\"1\\" """);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P%221%5C", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "alice",
            answer
                .Body
                .GetProperty("login")
                .GetString());

        Assert.Equal(
            "P\"1\\",
            answer
                .Body
                .GetProperty("personnelNumber")
                .GetString());
    }

    [Fact]
    public async Task Put_GroupWithMemberKeys_CreatesTheGroupWithTheUsersTheKeysSelect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var alice = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var bob = await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-1","P-2"]}""");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(
            ["P-1", "P-2"],
            answer
                .Body
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member.GetString())
                .Order(StringComparer.Ordinal)
                .ToArray());

        var page = await host.ReadScimAsync("/Groups?filter=externalId%20eq%20%22G-1%22", cancellationToken);
        var group = page
            .GetProperty("Resources")[0];

        Assert.Equal(
            new[] { alice, bob }.Order(StringComparer.Ordinal),
            group
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Put_GroupWithAMemberKeyOfNoUser_Returns422AndCreatesNoGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-1","P-9"]}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            "A member key matches no user.",
            answer
                .Body
                .GetProperty("detail")
                .GetString());

        Assert.Equal("missing-member", Text(answer.Body, "code"));
        var page = await host.ReadScimAsync("/Groups", cancellationToken);
        Assert.Equal(
            0,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Patch_GroupMembersNull_RemovesEveryMember()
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
        var answer = await host.SendAsync(HttpMethod.Patch, "/groups/G-1", cancellationToken, """{"members":null}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Empty(
            answer
                .Body
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            "Team",
            answer
                .Body
                .GetProperty("title")
                .GetString());
    }
}
