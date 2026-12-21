namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string DeletionOwner = "source-a";

    // WHY: Rollback contract: a delete from another inventory must neither find the user nor touch the owning group,
    // so the group keeps its version.
    [Theory]
    [MemberData(nameof(ForeignTenants))]
    public async Task DeleteUser_FromAnotherInventory_Returns404AndKeepsTheGroupVersion(
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventories = await SeparateInventoriesAsync(other, cancellationToken);

        // Act
        using var denied = await SendAsync(HttpMethod.Delete, "Users/" + inventories.First, other, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var same = await RevalidateAsync(
            inventories.LocalGroup,
            DeletionOwner,
            inventories.LocalTag,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ForeignTenants))]
    public async Task DeleteUser_GroupMember_RevalidatesTheOwningGroupWithoutTheMember(
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventories = await SeparateInventoriesAsync(other, cancellationToken);

        // Act
        using var deleted = await SendAsync(
            HttpMethod.Delete,
            "Users/" + inventories.First,
            DeletionOwner,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var modified = await RevalidateAsync(
            inventories.LocalGroup,
            DeletionOwner,
            inventories.LocalTag,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, modified.StatusCode);
        Assert.NotNull(modified.Headers.ETag);
        Assert.NotEqual(inventories.LocalTag, modified.Headers.ETag);
        using var members = await ReadAsync(modified, cancellationToken);
        Assert.Equal(
            inventories.Survivor,
            Assert
                .Single(
                    members
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    // WHY: Rollback contract: the conditional delete with the version from before the member deletion must fail and
    // leave the group at its current version.
    [Theory]
    [MemberData(nameof(ForeignTenants))]
    public async Task DeleteGroup_VersionFromBeforeTheMemberDeletion_Returns412AndKeepsTheGroup(
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventories = await SeparateInventoriesAsync(other, cancellationToken);
        var current = await DeleteFirstMemberAsync(inventories, cancellationToken);
        using var stale = new HttpRequestMessage(HttpMethod.Delete, new Uri(inventories.LocalGroup, UriKind.Relative));
        stale.Headers.Authorization = new AuthenticationHeaderValue("Bearer", DeletionOwner);
        stale.Headers.IfMatch.Add(inventories.LocalTag);

        // Act
        using var rejected = await Client.SendAsync(stale, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, rejected.StatusCode);
        using var stillPresent = await RevalidateAsync(
            inventories.LocalGroup,
            DeletionOwner,
            current,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotModified, stillPresent.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ForeignTenants))]
    public async Task GetUser_DeletedMember_Returns404(
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventories = await SeparateInventoriesAsync(other, cancellationToken);
        await DeleteFirstMemberAsync(inventories, cancellationToken);

        // Act
        using var gone = await SendAsync(
            HttpMethod.Get,
            "Users/" + inventories.First,
            DeletionOwner,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Theory]
    [InlineData("source-b", "Groups?filter=members.value eq ")]
    [InlineData("tenant-b", "Groups?filter=members.value eq ")]
    [InlineData("source-b", "Users?filter=id eq ")]
    [InlineData("tenant-b", "Users?filter=id eq ")]
    public async Task GetResources_FilterOnTheDeletedMemberId_FindsNothing(
        string other,
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventories = await SeparateInventoriesAsync(other, cancellationToken);
        await DeleteFirstMemberAsync(inventories, cancellationToken);
        var separator = query.IndexOf('=', StringComparison.Ordinal) + 1;
        var target = query[..separator]
            + Uri.EscapeDataString(query[separator..] + JsonSerializer.Serialize(inventories.First));

        // Act
        using var search = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var noMatch = await ReadAsync(search, cancellationToken);
        Assert.Empty(
            noMatch
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Theory]
    [MemberData(nameof(ForeignTenants))]
    public async Task DeleteUser_OwningInventory_LeavesTheForeignGroupUnchanged(
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventories = await SeparateInventoriesAsync(other, cancellationToken);

        // Act
        using var deleted = await SendAsync(
            HttpMethod.Delete,
            "Users/" + inventories.First,
            DeletionOwner,
            cancellationToken);

        // Assert
        using var untouched = await RevalidateAsync(
            inventories.ForeignGroup,
            other,
            inventories.ForeignTag,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotModified, untouched.StatusCode);
        using var foreignRead = await SendAsync(HttpMethod.Get, inventories.ForeignGroup, other, cancellationToken);
        using var otherMembers = await ReadAsync(foreignRead, cancellationToken);
        Assert.Equal(
            inventories.Foreign,
            Assert
                .Single(
                    otherMembers
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ForeignTenants))]
    public async Task PostUser_SameNameAfterTheDeletion_CreatesAFreshUserOutsideTheGroup(
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventories = await SeparateInventoriesAsync(other, cancellationToken);
        var current = await DeleteFirstMemberAsync(inventories, cancellationToken);

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            DeletionOwner,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"shared"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        var replacement = body
            .RootElement
            .GetProperty("id")
            .GetString();

        Assert.NotEqual(inventories.First, replacement);
        using var fresh = await SendAsync(HttpMethod.Get, "Users/" + replacement, DeletionOwner, cancellationToken);
        using var freshUser = await ReadAsync(fresh, cancellationToken);
        Assert.False(freshUser.RootElement.TryGetProperty("groups", out _));
        using var stable = await RevalidateAsync(inventories.LocalGroup, DeletionOwner, current, cancellationToken);
        Assert.Equal(HttpStatusCode.NotModified, stable.StatusCode);
    }

    private async Task<SeparateInventories> SeparateInventoriesAsync(
        string other,
        CancellationToken cancellationToken
    )
    {
        var first = await CreateUserAsync(DeletionOwner, "shared", cancellationToken);
        var survivor = await CreateUserAsync(DeletionOwner, "remaining", cancellationToken);
        var foreign = await CreateUserAsync(other, "shared", cancellationToken);
        var localGroup = await CreateGroupAsync(DeletionOwner, [first, survivor], cancellationToken);
        var foreignGroup = await CreateGroupAsync(other, [foreign], cancellationToken);
        using var localBefore = await SendAsync(HttpMethod.Get, localGroup, DeletionOwner, cancellationToken);
        using var foreignBefore = await SendAsync(HttpMethod.Get, foreignGroup, other, cancellationToken);

        return new SeparateInventories(
            first,
            survivor,
            foreign,
            localGroup,
            foreignGroup,
            Assert.IsType<EntityTagHeaderValue>(localBefore.Headers.ETag, exactMatch: false),
            Assert.IsType<EntityTagHeaderValue>(foreignBefore.Headers.ETag, exactMatch: false));
    }

    private async Task<EntityTagHeaderValue> DeleteFirstMemberAsync(
        SeparateInventories inventories,
        CancellationToken cancellationToken
    )
    {
        using var deleted = await SendAsync(
            HttpMethod.Delete,
            "Users/" + inventories.First,
            DeletionOwner,
            cancellationToken);

        RequireOutcome(HttpStatusCode.NoContent, deleted.StatusCode);
        using var modified = await SendAsync(HttpMethod.Get, inventories.LocalGroup, DeletionOwner, cancellationToken);

        return Assert.IsType<EntityTagHeaderValue>(modified.Headers.ETag, exactMatch: false);
    }

    private async Task<string> CreateUserAsync(
        string actor,
        string name,
        CancellationToken cancellationToken
    )
    {
        var body = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.User.Id },
                userName = name,
            });

        using var response = await SendAsync(HttpMethod.Post, "Users", actor, body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, response.StatusCode);
        using var user = await ReadAsync(response, cancellationToken);

        return Assert.IsType<string>(
            user
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private async Task<string> CreateGroupAsync(
        string actor,
        string[] ids,
        CancellationToken cancellationToken
    )
    {
        var body = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.Group.Id },
                displayName = "shared",
                members = ids.Select(id => new { value = id }),
            });

        using var response = await SendAsync(HttpMethod.Post, "Groups", actor, body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, response.StatusCode);
        using var group = await ReadAsync(response, cancellationToken);

        return "Groups/"
            + group
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private async Task<HttpResponseMessage> RevalidateAsync(
        string route,
        string actor,
        EntityTagHeaderValue tag,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(route, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.IfNoneMatch.Add(tag);

        return await Client.SendAsync(request, cancellationToken);
    }

    private sealed record SeparateInventories(
        string First,
        string Survivor,
        string Foreign,
        string LocalGroup,
        string ForeignGroup,
        EntityTagHeaderValue LocalTag,
        EntityTagHeaderValue ForeignTag
    );
}
