namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string MembershipOwner = "cache";
    private static readonly string[] s_patchSchemas = [ScimMessageUris.PatchOp];

    [Fact]
    public async Task PatchGroup_ReplaceAfterRemovingItsTarget_Returns400NoTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await NestUserTwiceAsync(cancellationToken);

        // Act
        using var failed = await SendAsync(
            HttpMethod.Patch,
            nested.Parent,
            MembershipOwner,
            nested.RemoveThenReplace(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        using var error = await ReadAsync(failed, cancellationToken);
        Assert.Equal(
            "noTarget",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: the failed replace must leave the journal, the user's version and both nested
    // memberships exactly as they were before the patch.
    [Fact]
    public async Task PatchGroup_ReplaceAfterRemovingItsTarget_KeepsJournalVersionAndNestedMembership()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await NestUserTwiceAsync(cancellationToken);
        using var original = await SendAsync(HttpMethod.Get, nested.UserPath, MembershipOwner, cancellationToken);
        if (original.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value original.Headers.ETag is missing.");
        }

        var count = await CountJournalEntriesAsync(cancellationToken);

        // Act
        using var failed = await SendAsync(
            HttpMethod.Patch,
            nested.Parent,
            MembershipOwner,
            nested.RemoveThenReplace(),
            cancellationToken);

        // Assert
        Assert.Equal(count, await CountJournalEntriesAsync(cancellationToken));
        using var current = await SendAsync(HttpMethod.Get, nested.UserPath, MembershipOwner, cancellationToken);
        Assert.Equal(original.Headers.ETag, current.Headers.ETag);
        using var body = await ReadAsync(current, cancellationToken);
        var links = body
            .RootElement
            .GetProperty("groups")
            .EnumerateArray()
            .ToDictionary(item => Assert.IsType<string>(
                item
                    .GetProperty("value")
                    .GetString(),
                exactMatch: false));

        Assert.Equal(
            "indirect",
            links[nested.ParentId]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "direct",
            links[nested.ChildId]
                .GetProperty("type")
                .GetString());
    }

    [Fact]
    public async Task PatchGroup_RemoveNestedChildGroup_LeavesTheUserOnlyInTheChild()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await NestUserTwiceAsync(cancellationToken);
        using var original = await SendAsync(HttpMethod.Get, nested.UserPath, MembershipOwner, cancellationToken);

        // Act
        using var committed = await SendAsync(
            HttpMethod.Patch,
            nested.Parent,
            MembershipOwner,
            nested.RemoveOnly(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, committed.StatusCode);
        using var changed = await RevalidateAsync(
            nested.UserPath,
            MembershipOwner,
            Assert.IsType<EntityTagHeaderValue>(original.Headers.ETag, exactMatch: false),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var updated = await ReadAsync(changed, cancellationToken);
        Assert.Equal(
            nested.ChildId,
            Assert
                .Single(
                    updated
                        .RootElement
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    // WHY: Rollback contract: removing the invalid foreign member later in the same patch must not hide the first
    // error, so the whole patch fails and the group keeps its version.
    [Theory]
    [InlineData("add", false)]
    [InlineData("replace", false)]
    [InlineData("add", true)]
    public async Task PatchGroup_ForeignMemberRemovedLaterInThePatch_Returns400InvalidValueWithoutChanges(
        string action,
        bool pathless
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var foreign = await CreateUserAsync("source-b", "foreign-member", cancellationToken);
        var local = await CreateUserAsync(MembershipOwner, "valid-member", cancellationToken);
        var group = await CreateGroupAsync(MembershipOwner, [local], cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, group, MembershipOwner, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        using var result = await SendAsync(
            HttpMethod.Patch,
            group,
            MembershipOwner,
            AddThenRemoveMemberPatch(action, pathless, local, foreign),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        using var error = await ReadAsync(result, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var same = await RevalidateAsync(group, MembershipOwner, before.Headers.ETag, cancellationToken);
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
    }

    [Theory]
    [InlineData("add", false)]
    [InlineData("replace", false)]
    [InlineData("add", true)]
    public async Task PatchGroup_LocalMemberRemovedLaterInThePatch_AppliesEveryOperation(
        string action,
        bool pathless
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var local = await CreateUserAsync(MembershipOwner, "valid-member", cancellationToken);
        var group = await CreateGroupAsync(MembershipOwner, [local], cancellationToken);
        var candidate = await CreateUserAsync(MembershipOwner, "temporary-member", cancellationToken);

        // Act
        using var result = await SendAsync(
            HttpMethod.Patch,
            group,
            MembershipOwner,
            AddThenRemoveMemberPatch(action, pathless, local, candidate),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        using var updated = await ReadAsync(result, cancellationToken);
        Assert.Equal(
            "after-removal",
            updated
                .RootElement
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            local,
            Assert
                .Single(
                    updated
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    private async Task<NestedUser> NestUserTwiceAsync(
        CancellationToken cancellationToken
    )
    {
        var user = await CreateUserAsync(MembershipOwner, "nested-member", cancellationToken);
        var child = await CreateGroupAsync(MembershipOwner, [user], cancellationToken);
        var childId = child
            .Split('/')[1];

        var parent = await CreateGroupAsync(MembershipOwner, [childId], cancellationToken);

        return new NestedUser(
            "Users/" + user,
            parent,
            parent
                .Split('/')[1],
            childId);
    }

    private static string AddThenRemoveMemberPatch(
        string action,
        bool pathless,
        string local,
        string target
    )
    {
        var members = new[] { new { value = local }, new { value = target } };
        var first = pathless
            ? JsonSerializer.SerializeToElement(
                new
                {
                    op = action,
                    value = new { members },
                })
            : JsonSerializer.SerializeToElement(
                new
                {
                    op = action,
                    path = "members",
                    value = members,
                });

        return JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    first,
                    JsonSerializer.SerializeToElement(
                        new
                        {
                            op = "remove",
                            path = "members[value eq " + JsonSerializer.Serialize(target) + "]",
                        }),
                    JsonSerializer.SerializeToElement(
                        new
                        {
                            op = "replace",
                            path = "displayName",
                            value = "after-removal",
                        }),
                },
            });
    }

    private sealed record NestedUser(
        string UserPath,
        string Parent,
        string ParentId,
        string ChildId
    )
    {
        private object Remove => new
        {
            op = "remove",
            path = "members[value eq " + JsonSerializer.Serialize(ChildId) + "]",
        };

        internal string RemoveThenReplace() => JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    Remove,
                    new
                    {
                        op = "replace",
                        path = "members[value eq " + JsonSerializer.Serialize(ChildId) + "]",
                        value = new { value = ChildId },
                    },
                },
            });

        internal string RemoveOnly() => JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[] { Remove },
            });
    }
}
