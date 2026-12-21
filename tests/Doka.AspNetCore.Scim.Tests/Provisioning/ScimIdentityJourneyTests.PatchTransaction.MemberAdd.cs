namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchGroup_FirstMemberAdd_AddsTheMemberNextToTheExistingOne(
        bool pathless
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (existing, member, group) = await CreateMemberAddFixtureAsync(cancellationToken);

        // Act
        using var first = await PatchGroupAsync(group, [MemberAdd(pathless, member)], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var currentGroup = await SendAsync(HttpMethod.Get, group, "cache", cancellationToken);
        using var state = await ReadAsync(currentGroup, cancellationToken);
        var ids = state
            .RootElement
            .GetProperty("members")
            .EnumerateArray()
            .Select(entry => entry
                .GetProperty("value")
                .GetString())
            .ToArray();

        Assert.Equal(2, ids.Length);
        Assert.Contains(existing, ids);
        Assert.Contains(member, ids);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchGroup_RepeatedMemberAdd_KeepsBothResourceVersionsAndTheJournal(
        bool pathless
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, member, group) = await CreateMemberAddFixtureAsync(cancellationToken);
        var add = MemberAdd(pathless, member);
        using var first = await PatchGroupAsync(group, [add], cancellationToken);
        RequireOutcome(HttpStatusCode.OK, first.StatusCode);
        using var currentGroup = await SendAsync(HttpMethod.Get, group, "cache", cancellationToken);
        using var currentUser = await SendAsync(HttpMethod.Get, "Users/" + member, "cache", cancellationToken);
        if (currentGroup.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value currentGroup.Headers.ETag is missing.");
        }

        if (currentUser.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value currentUser.Headers.ETag is missing.");
        }

        using var state = await ReadAsync(currentGroup, cancellationToken);
        var count = await CountJournalEntriesAsync(cancellationToken);

        // Act
        using var repeated = await PatchGroupAsync(group, [add], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        using var result = await ReadAsync(repeated, cancellationToken);
        Assert.True(JsonElement.DeepEquals(state.RootElement, result.RootElement));
        using var stableGroup = await RevalidateAsync(group, "cache", currentGroup.Headers.ETag, cancellationToken);
        using var stableUser = await RevalidateAsync(
            "Users/" + member,
            "cache",
            currentUser.Headers.ETag,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotModified, stableGroup.StatusCode);
        Assert.Equal(HttpStatusCode.NotModified, stableUser.StatusCode);
        Assert.Equal(count, await CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchGroup_RepeatedMemberAddWithAnotherChange_CommitsOnlyTheOtherChange(
        bool pathless
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, member, group) = await CreateMemberAddFixtureAsync(cancellationToken);
        var add = MemberAdd(pathless, member);
        using var first = await PatchGroupAsync(group, [add], cancellationToken);
        RequireOutcome(HttpStatusCode.OK, first.StatusCode);
        using var currentGroup = await SendAsync(HttpMethod.Get, group, "cache", cancellationToken);
        if (currentGroup.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value currentGroup.Headers.ETag is missing.");
        }

        using var state = await ReadAsync(currentGroup, cancellationToken);
        var count = await CountJournalEntriesAsync(cancellationToken);
        var externalId = new
        {
            op = "add",
            path = "externalId",
            value = "group-reference",
        };

        // Act
        using var mixed = await PatchGroupAsync(group, [add, externalId], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, mixed.StatusCode);
        using var changed = await RevalidateAsync(group, "cache", currentGroup.Headers.ETag, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var modified = await ReadAsync(changed, cancellationToken);
        Assert.Equal(
            "group-reference",
            modified
                .RootElement
                .GetProperty("externalId")
                .GetString());

        Assert.True(
            JsonElement.DeepEquals(
                state.RootElement.GetProperty("members"),
                modified.RootElement.GetProperty("members")));

        Assert.Equal(count + 1, await CountJournalEntriesAsync(cancellationToken));
    }

    private async Task<(string Existing, string Member, string Group)> CreateMemberAddFixtureAsync(
        CancellationToken cancellationToken
    )
    {
        var existing = await CreateUserAsync("cache", "original-member", cancellationToken);
        var member = await CreateUserAsync("cache", "added-member", cancellationToken);
        var group = await CreateGroupAsync("cache", [existing], cancellationToken);

        return (existing, member, group);
    }

    private static object MemberAdd(
        bool pathless,
        string member
    )
    {
        var members = new[] { new { value = member } };

        return pathless
            ? new
            {
                op = "add",
                value = new { members },
            }
            : new
            {
                op = "add",
                path = "members",
                value = members,
            };
    }

    private Task<HttpResponseMessage> PatchGroupAsync(
        string group,
        object[] operations,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        group,
        "cache",
        JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = operations,
            }),
        cancellationToken);
}
