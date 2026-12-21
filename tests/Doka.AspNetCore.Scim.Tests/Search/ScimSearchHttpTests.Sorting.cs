using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on sorting by complex values and memberships and on versions that follow group renames.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData(0, "first")]
    [InlineData(1, "second")]
    [InlineData(2, "absent")]
    public async Task List_SortByEmailValue_OrdersByThePrimaryOrFirstEmailWithUsersWithoutEmailsLast(
        int index,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeEmailSortAsync(cancellationToken);
        var path = await PathToPageAsync("Users?sortBy=emails.value&count=1", "alice", index, cancellationToken);

        // Act
        var page = await PageAsync(path, "alice", cancellationToken);

        // Assert
        Assert.Equal(expected, FirstUserName(page));
    }

    [Theory]
    [InlineData(0, "alpha")]
    [InlineData(1, "zulu")]
    [InlineData(2, "absent")]
    public async Task List_SortByMemberDisplay_OrdersByTheFirstVisibleMemberWithGroupsWithoutMembersLast(
        int index,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeMemberDisplaySortAsync(cancellationToken);
        var path = await PathToPageAsync("Groups?sortBy=members.display&count=1", "all", index, cancellationToken);

        // Act
        var page = await PageAsync(path, "all", cancellationToken);

        // Assert
        Assert.Equal(expected, (string?)page["Resources"]?[0]?["displayName"]);
    }

    [Fact]
    public async Task Get_MemberOfAGroup_SendsItsVersionInTheBodyAndAsTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var membership = await ArrangeMembershipAsync(cancellationToken);

        // Act
        var version = await ReadVersionAsync(membership.UserId, cancellationToken);

        // Assert
        Assert.NotNull(version.Body);
        Assert.Equal(version.Body, version.Tag);
    }

    [Fact]
    public async Task PostSearch_CurrentVersionOfAMember_FindsTheMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var membership = await ArrangeMembershipAsync(cancellationToken);
        var version = await ReadVersionAsync(membership.UserId, cancellationToken);

        // Act
        var matching = await CountVersionAsync(version.Body, cancellationToken);

        // Assert
        Assert.Equal(1, matching);
    }

    [Fact]
    public async Task Get_MemberAfterItsGroupWasRenamed_SendsANewVersionInTheBodyAndAsTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var membership = await ArrangeMembershipAsync(cancellationToken);
        var original = await ReadVersionAsync(membership.UserId, cancellationToken);
        await RenameGroupAsync(membership.GroupId, cancellationToken);

        // Act
        var renamed = await ReadVersionAsync(membership.UserId, cancellationToken);

        // Assert
        Assert.NotEqual(original.Body, renamed.Body);
        Assert.Equal(renamed.Body, renamed.Tag);
    }

    [Fact]
    public async Task PostSearch_VersionOfAMemberBeforeItsGroupWasRenamed_FindsNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var membership = await ArrangeMembershipAsync(cancellationToken);
        var original = await ReadVersionAsync(membership.UserId, cancellationToken);
        await RenameGroupAsync(membership.GroupId, cancellationToken);

        // Act
        var matching = await CountVersionAsync(original.Body, cancellationToken);

        // Assert
        Assert.Equal(0, matching);
    }

    [Fact]
    public async Task PostSearch_VersionOfAMemberAfterItsGroupWasRenamed_FindsTheMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var membership = await ArrangeMembershipAsync(cancellationToken);
        await RenameGroupAsync(membership.GroupId, cancellationToken);
        var renamed = await ReadVersionAsync(membership.UserId, cancellationToken);

        // Act
        var matching = await CountVersionAsync(renamed.Body, cancellationToken);

        // Assert
        Assert.Equal(1, matching);
    }

    /// <summary>Follows the next cursor from the first page to the page with the given index.</summary>
    private async Task<string> PathToPageAsync(
        string firstPage,
        string actor,
        int index,
        CancellationToken cancellationToken
    )
    {
        var path = firstPage;
        for (var page = 0; page < index; page++)
        {
            path = firstPage + "&cursor=" + CursorOf(await PageAsync(path, actor, cancellationToken), "nextCursor");
        }

        return path;
    }

    /// <summary>
    /// Creates first, whose primary email sorts before its other one, second with two plain emails and absent
    /// without emails.
    /// </summary>
    private async Task ArrangeEmailSortAsync(
        CancellationToken cancellationToken
    )
    {
        await AddWithEmailsAsync(
            "first",
            new JsonArray(
                new JsonObject { ["value"] = "z@example.org" },
                new JsonObject
                {
                    ["primary"] = true,
                    ["value"] = "a@example.org",
                }),
            cancellationToken);

        await AddWithEmailsAsync(
            "second",
            new JsonArray(
                new JsonObject { ["value"] = "b@example.org" },
                new JsonObject { ["value"] = "0@example.org" }),
            cancellationToken);

        await CreateAsync("absent", cancellationToken);
    }

    private async Task AddWithEmailsAsync(
        string name,
        JsonArray emails,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            "Users",
            "alice",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = name,
                ["emails"] = emails,
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();
    }

    /// <summary>Creates a member and the groups zulu and alpha that show it and absent without members.</summary>
    private async Task ArrangeMemberDisplaySortAsync(
        CancellationToken cancellationToken
    )
    {
        var id = await CreateMemberAsync(cancellationToken);
        foreach (var (group, display) in new[] { ("zulu", "Zulu"), ("absent", null), ("alpha", "Alpha") })
        {
            var body = new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = group,
            };

            if (display is not null)
            {
                body["members"] = new JsonArray(
                    new JsonObject
                    {
                        ["value"] = id,
                        ["type"] = "User",
                        ["display"] = display,
                    });
            }

            using var created = await SendAsync("Groups", "all", body, cancellationToken);
            created.EnsureSuccessStatusCode();
        }
    }

    private async Task<string> CreateMemberAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateAsync("member", cancellationToken);

        return (string?)(await PageAsync("Users", "all", cancellationToken))["Resources"]?[0]?["id"]
            ?? throw new InvalidOperationException("The member has no id.");
    }

    /// <summary>Creates a member and the group Original that holds it, with manager display for every target.</summary>
    private async Task<Membership> ArrangeMembershipAsync(
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<FixturePolicies>()
            .ManagerTargets = new ScimManagerDisplayTargets(null);

        var id = await CreateMemberAsync(cancellationToken);
        using var created = await SendAsync(
            "Groups",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = "Original",
                ["members"] = new JsonArray(
                    new JsonObject
                    {
                        ["value"] = id,
                        ["type"] = "User",
                    }),
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();
        var group = (string?)(await BodyAsync(created, cancellationToken))["id"]
            ?? throw new InvalidOperationException("The group has no id.");

        return new Membership(id, group);
    }

    private async Task RenameGroupAsync(
        string group,
        CancellationToken cancellationToken
    )
    {
        using var patch = new HttpRequestMessage(HttpMethod.Patch, new Uri("Groups/" + group, UriKind.Relative));
        patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "all");
        patch.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"Renamed"}]}""",
            Encoding.UTF8,
            "application/scim+json");

        using var updated = await Client.SendAsync(patch, cancellationToken);
        updated.EnsureSuccessStatusCode();
    }

    private async Task<ResourceVersion> ReadVersionAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        using var direct = await SendAsync("Users/" + id, "all", cancellationToken);
        var version = (string?)(await BodyAsync(direct, cancellationToken))["meta"]?["version"];

        return new ResourceVersion(version, direct.Headers.ETag?.ToString());
    }

    /// <summary>Counts the users whose version equals the given one, sorted by version.</summary>
    private async Task<int?> CountVersionAsync(
        string? version,
        CancellationToken cancellationToken
    )
    {
        using var query = await SendAsync(
            "Users/.search",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(SearchSchema),
                ["filter"] = "meta.version eq " + JsonSerializer.Serialize(version),
                ["sortBy"] = "meta.version",
            },
            cancellationToken);

        query.EnsureSuccessStatusCode();

        return (int?)(await BodyAsync(query, cancellationToken))["totalResults"];
    }

    /// <summary>A member and the group that holds it.</summary>
    private sealed record Membership(
        string UserId,
        string GroupId
    );

    /// <summary>The version in the body of a read and its entity tag.</summary>
    private sealed record ResourceVersion(
        string? Body,
        string? Tag
    );
}
