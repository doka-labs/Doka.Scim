namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string AncestorActor = "cache";
    private const string RenamedAncestorFilter = "groups[type eq \"indirect\" and display eq \"renamed-ancestor\"]";

    [Fact]
    public async Task GetUser_DirectMemberOfBothNestedGroups_ListsBothAsDirect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);

        // Act
        using var before = await SendAsync(HttpMethod.Get, ancestor.Path, AncestorActor, cancellationToken);

        // Assert
        Assert.NotNull(before.Headers.ETag);
        using var original = await ReadAsync(before, cancellationToken);
        var originalLinks = original
            .RootElement
            .GetProperty("groups")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(2, originalLinks.Length);
        Assert.All(
            originalLinks,
            link => Assert.Equal(
                "direct",
                link
                    .GetProperty("type")
                    .GetString()));
    }

    [Fact]
    public async Task PatchAncestor_RemoveTheDirectMember_KeepsOnlyTheInnerGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);

        // Act
        using var patched = await RemoveDirectAncestorMemberAsync(ancestor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        using var remaining = await ReadAsync(patched, cancellationToken);
        Assert.Equal(
            ancestor.InnerId,
            Assert
                .Single(
                    remaining
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task PatchAncestor_RemoveTheDirectMember_RevalidatesTheUserWithAnIndirectAncestorLink()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, ancestor.Path, AncestorActor, cancellationToken);

        // Act
        using var patched = await RemoveDirectAncestorMemberAsync(ancestor, cancellationToken);

        // Assert
        using var indirect = await RevalidateAsync(
            ancestor.Path,
            AncestorActor,
            Assert.IsType<EntityTagHeaderValue>(before.Headers.ETag, exactMatch: false),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, indirect.StatusCode);
        Assert.NotNull(indirect.Headers.ETag);
        Assert.NotEqual(before.Headers.ETag, indirect.Headers.ETag);
        using var updated = await ReadAsync(indirect, cancellationToken);
        var affiliations = updated
            .RootElement
            .GetProperty("groups")
            .EnumerateArray()
            .ToDictionary(
                link => Assert.IsType<string>(
                    link
                        .GetProperty("value")
                        .GetString(),
                    exactMatch: false),
                link => link
                    .GetProperty("type")
                    .GetString());

        Assert.Equal(2, affiliations.Count);
        Assert.Equal("direct", affiliations[ancestor.InnerId]);
        Assert.Equal("indirect", affiliations[ancestor.OuterId]);
    }

    [Fact]
    public async Task PatchAncestor_Rename_RevalidatesTheUsersIndirectLinkWithTheNewDisplay()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);
        using var patched = await RemoveDirectAncestorMemberAsync(ancestor, cancellationToken);
        using var indirect = await SendAsync(HttpMethod.Get, ancestor.Path, AncestorActor, cancellationToken);

        // Act
        using var renamed = await RenameAncestorAsync(ancestor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        using var changed = await RevalidateAsync(
            ancestor.Path,
            AncestorActor,
            Assert.IsType<EntityTagHeaderValue>(indirect.Headers.ETag, exactMatch: false),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotNull(changed.Headers.ETag);
        Assert.NotEqual(indirect.Headers.ETag, changed.Headers.ETag);
        using var representation = await ReadAsync(changed, cancellationToken);
        var links = representation
            .RootElement
            .GetProperty("groups")
            .EnumerateArray()
            .ToDictionary(item => Assert.IsType<string>(
                item
                    .GetProperty("value")
                    .GetString(),
                exactMatch: false));

        Assert.Equal(2, links.Count);
        Assert.Equal(
            "direct",
            links[ancestor.InnerId]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "indirect",
            links[ancestor.OuterId]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "renamed-ancestor",
            links[ancestor.OuterId]
                .GetProperty("display")
                .GetString());
    }

    [Fact]
    public async Task GetUsers_IndirectGroupDisplayFilter_FindsTheMemberOfTheRenamedAncestor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);
        using var patched = await RemoveDirectAncestorMemberAsync(ancestor, cancellationToken);
        using var renamed = await RenameAncestorAsync(ancestor, cancellationToken);

        // Act
        using var match = await SendAsync(
            HttpMethod.Get,
            "Users?filter=" + Uri.EscapeDataString(RenamedAncestorFilter),
            AncestorActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, match.StatusCode);
        using var list = await ReadAsync(match, cancellationToken);
        Assert.Equal(
            ancestor.User,
            Assert
                .Single(
                    list
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task DeleteAncestor_IndirectMember_RevalidatesTheUserWithOnlyTheInnerGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);
        using var patched = await RemoveDirectAncestorMemberAsync(ancestor, cancellationToken);
        using var renamed = await RenameAncestorAsync(ancestor, cancellationToken);
        using var changed = await SendAsync(HttpMethod.Get, ancestor.Path, AncestorActor, cancellationToken);

        // Act
        using var deleted = await SendAsync(HttpMethod.Delete, ancestor.Outer, AncestorActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var removed = await RevalidateAsync(
            ancestor.Path,
            AncestorActor,
            Assert.IsType<EntityTagHeaderValue>(changed.Headers.ETag, exactMatch: false),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.NotNull(removed.Headers.ETag);
        Assert.NotEqual(changed.Headers.ETag, removed.Headers.ETag);
        using var current = await ReadAsync(removed, cancellationToken);
        Assert.Equal(
            ancestor.InnerId,
            Assert
                .Single(
                    current
                        .RootElement
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task GetUsers_IndirectGroupDisplayFilterAfterTheAncestorDeletion_FindsNoUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);
        using var patched = await RemoveDirectAncestorMemberAsync(ancestor, cancellationToken);
        using var renamed = await RenameAncestorAsync(ancestor, cancellationToken);
        using var deleted = await SendAsync(HttpMethod.Delete, ancestor.Outer, AncestorActor, cancellationToken);

        // Act
        using var noMatch = await SendAsync(
            HttpMethod.Get,
            "Users?filter=" + Uri.EscapeDataString(RenamedAncestorFilter),
            AncestorActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, noMatch.StatusCode);
        using var empty = await ReadAsync(noMatch, cancellationToken);
        Assert.Empty(
            empty
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());
    }

    // WHY: Removing the direct member, renaming and deleting the ancestor is the ordered sequence under test; the
    // contract is that none of these ancestor changes revalidates the inner group.
    [Fact]
    public async Task ChangeAncestor_RemoveRenameAndDelete_LeavesTheInnerGroupVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ancestor = await NestUnderAncestorAsync(cancellationToken);
        using var innerBefore = await SendAsync(HttpMethod.Get, ancestor.Inner, AncestorActor, cancellationToken);
        if (innerBefore.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value innerBefore.Headers.ETag is missing.");
        }

        // Act
        using var patched = await RemoveDirectAncestorMemberAsync(ancestor, cancellationToken);
        using var renamed = await RenameAncestorAsync(ancestor, cancellationToken);
        using var deleted = await SendAsync(HttpMethod.Delete, ancestor.Outer, AncestorActor, cancellationToken);

        // Assert
        using var stable = await RevalidateAsync(
            ancestor.Inner,
            AncestorActor,
            innerBefore.Headers.ETag,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotModified, stable.StatusCode);
    }

    private async Task<NestedAncestor> NestUnderAncestorAsync(
        CancellationToken cancellationToken
    )
    {
        var user = await CreateUserAsync(AncestorActor, "nested-member", cancellationToken);
        var inner = await CreateGroupAsync(AncestorActor, [user], cancellationToken);
        var innerId = inner
            .Split('/')[1];

        var outer = await CreateGroupAsync(AncestorActor, [innerId, user], cancellationToken);

        return new NestedAncestor(
            user,
            "Users/" + user,
            inner,
            innerId,
            outer,
            outer
                .Split('/')[1]);
    }

    private Task<HttpResponseMessage> RemoveDirectAncestorMemberAsync(
        NestedAncestor ancestor,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        ancestor.Outer,
        AncestorActor,
        JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "remove",
                        path = "members[value eq " + JsonSerializer.Serialize(ancestor.User) + "]",
                    },
                },
            }),
        cancellationToken);

    private Task<HttpResponseMessage> RenameAncestorAsync(
        NestedAncestor ancestor,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        ancestor.Outer,
        AncestorActor,
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
        {"op":"replace","path":"displayName","value":"renamed-ancestor"}]}
        """,
        cancellationToken);

    private sealed record NestedAncestor(
        string User,
        string Path,
        string Inner,
        string InnerId,
        string Outer,
        string OuterId
    );
}
