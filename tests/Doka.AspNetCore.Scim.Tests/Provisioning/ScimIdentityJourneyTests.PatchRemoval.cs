namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string RemovalActor = "cache";
    private const string KeptEmail = "keep@example.org";

    [Fact]
    public async Task PatchGroup_RemoveFilteredMemberAndAddAnother_SwapsTheMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var swap = await CreateMemberSwapAsync(cancellationToken);

        // Act
        using var swapped = await PatchMembersAsync(swap.Group, [swap.Remove, swap.Add], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, swapped.StatusCode);
        using var state = await ReadAsync(swapped, cancellationToken);
        Assert.Equal(
            swap.NewMember,
            Assert
                .Single(
                    state
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task PatchGroup_RepeatedFilteredRemoval_ChangesNeitherTheGroupNorTheJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var swap = await CreateMemberSwapAsync(cancellationToken);
        using var swapped = await PatchMembersAsync(swap.Group, [swap.Remove, swap.Add], cancellationToken);
        using var state = await ReadAsync(swapped, cancellationToken);
        var count = await CountJournalEntriesAsync(cancellationToken);

        // Act
        using var repeated = await PatchMembersAsync(swap.Group, [swap.Remove], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        using var read = await SendAsync(HttpMethod.Get, swap.Group, RemovalActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var current = await ReadAsync(read, cancellationToken);
        Assert.True(JsonElement.DeepEquals(state.RootElement, current.RootElement));
        Assert.Equal(count, await CountJournalEntriesAsync(cancellationToken));
    }

    [Fact]
    public async Task PatchGroup_SwappedMemberThenRepeatedRemoval_ListsTheGroupOnlyOnTheNewMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var swap = await CreateMemberSwapAsync(cancellationToken);
        using var swapped = await PatchMembersAsync(swap.Group, [swap.Remove, swap.Add], cancellationToken);

        // Act
        using var repeated = await PatchMembersAsync(swap.Group, [swap.Remove], cancellationToken);

        // Assert
        using var former = await SendAsync(HttpMethod.Get, "Users/" + swap.OldMember, RemovalActor, cancellationToken);
        using var active = await SendAsync(HttpMethod.Get, "Users/" + swap.NewMember, RemovalActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, former.StatusCode);
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        using var previousUser = await ReadAsync(former, cancellationToken);
        using var memberUser = await ReadAsync(active, cancellationToken);
        Assert.False(previousUser.RootElement.TryGetProperty("groups", out _));
        Assert.Equal(
            swap.Group,
            "Groups/"
            + Assert
                .Single(
                    memberUser
                        .RootElement
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task PatchUser_RemoveNickNameAndFilteredEmails_KeepsOnlyTheUnmatchedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateMailRemovalUserAsync(cancellationToken);

        // Act
        using var narrowed = await RemovePathsAsync(
            path,
            ["nickName", """emails[type eq "work"]"""],
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, narrowed.StatusCode);
        using var changed = await ReadAsync(narrowed, cancellationToken);
        Assert.False(changed.RootElement.TryGetProperty("nickName", out _));
        var survivor = Assert.Single(
            changed
                .RootElement
                .GetProperty("emails")
                .EnumerateArray());

        Assert.Equal(
            KeptEmail,
            survivor
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "home",
            survivor
                .GetProperty("type")
                .GetString());
    }

    // WHY: Rollback contract: removing the last email together with a protected attribute must fail as a whole, so the
    // stored user stays exactly as it was.
    [Theory]
    [InlineData(true, "userName")]
    [InlineData(true, "id")]
    [InlineData(false, "userName")]
    [InlineData(false, "id")]
    public async Task PatchUser_RemoveLastEmailWithAProtectedAttribute_Returns400MutabilityWithoutChanges(
        bool filterLast,
        string forbidden
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateMailRemovalUserAsync(cancellationToken);
        using var narrowed = await RemovePathsAsync(
            path,
            ["nickName", """emails[type eq "work"]"""],
            cancellationToken);

        using var changed = await ReadAsync(narrowed, cancellationToken);

        // Act
        using var refused = await RemovePathsAsync(path, [LastEmailPath(filterLast), forbidden], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var read = await SendAsync(HttpMethod.Get, path, RemovalActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.True(JsonElement.DeepEquals(changed.RootElement, stored.RootElement));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchUser_RemoveTheLastEmail_RemovesTheEmailsAndKeepsTheUser(
        bool filterLast
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateMailRemovalUserAsync(cancellationToken);
        using var narrowed = await RemovePathsAsync(
            path,
            ["nickName", """emails[type eq "work"]"""],
            cancellationToken);

        // Act
        using var removed = await RemovePathsAsync(path, [LastEmailPath(filterLast)], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        using var current = await SendAsync(HttpMethod.Get, path, RemovalActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        using var body = await ReadAsync(current, cancellationToken);
        Assert.False(body.RootElement.TryGetProperty("emails", out _));
        Assert.Equal(
            "mail-removal",
            body
                .RootElement
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task PatchUser_RemoveASubAttributeOfTheFilteredEmails_LeavesItUnassignedAndKeepsTheRecords()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateMailRemovalUserAsync(cancellationToken);

        // Act
        using var narrowed = await RemovePathsAsync(path, ["""emails[type eq "work"].type"""], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, narrowed.StatusCode);
        using var changed = await ReadAsync(narrowed, cancellationToken);
        var emails = changed
            .RootElement
            .GetProperty("emails")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(3, emails.Length);
        Assert.Equal(
            KeptEmail,
            Assert
                .Single(emails, email => email.TryGetProperty("type", out _))
                .GetProperty("value")
                .GetString());
    }

    private async Task<MemberSwap> CreateMemberSwapAsync(
        CancellationToken cancellationToken
    )
    {
        var oldMember = await CreateUserAsync(RemovalActor, "former-member", cancellationToken);
        var newMember = await CreateUserAsync(RemovalActor, "new-member", cancellationToken);
        var group = await CreateGroupAsync(RemovalActor, [oldMember], cancellationToken);
        var remove = new
        {
            op = "remove",
            path = "members[value eq " + JsonSerializer.Serialize(oldMember) + "]",
        };

        var add = new
        {
            op = "add",
            path = "members",
            value = new[] { new { value = newMember } },
        };

        return new MemberSwap(oldMember, newMember, group, remove, add);
    }

    private Task<HttpResponseMessage> PatchMembersAsync(
        string group,
        object[] operations,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        group,
        RemovalActor,
        JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = operations,
            }),
        cancellationToken);

    private static string LastEmailPath(
        bool filterLast
    ) => filterLast
        ? "emails[value eq \"" + KeptEmail + "\"]"
        : "emails";

    private async Task<string> CreateMailRemovalUserAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"mail-removal","nickName":"old",
             "emails":[{"value":"old1@example.org","type":"work"},{"value":"keep@example.org","type":"home"},
                      {"value":"old2@example.org","type":"work"}]}
            """,
            RemovalActor,
            cancellationToken);

        return "Users/" + id;
    }

    private Task<HttpResponseMessage> RemovePathsAsync(
        string path,
        string[] paths,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        path,
        RemovalActor,
        JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = paths.Select(field => new
                {
                    op = "remove",
                    path = field,
                }),
            }),
        cancellationToken);

    private sealed record MemberSwap(
        string OldMember,
        string NewMember,
        string Group,
        object Remove,
        object Add
    );
}
