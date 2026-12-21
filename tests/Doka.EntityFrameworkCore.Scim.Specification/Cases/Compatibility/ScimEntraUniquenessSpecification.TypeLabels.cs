namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_GroupsWithTypedMembers_AcceptsActivationBecauseTypeLabelsAreNoRule(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await CreateTypedGroupsAsync(host, cancellationToken);

        // Act
        var accepted = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.True(accepted.Accepted);
        Assert.Empty(accepted.Conflicts);
    }

    [Theory]
    [DatabaseLines]
    public async Task Put_GroupWithRepeatedMemberTypesOnceActive_KeepsEveryMemberType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var groups = await CreateTypedGroupsAsync(host, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var replaced = await host.SendAsync(
            HttpMethod.Put,
            "Groups/" + groups.Team,
            Typed("Team", groups.Users, [groups.Inner]),
            HttpStatusCode.OK,
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(
            ["Group", "User", "User", "User"],
            replaced
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("type")
                    .GetString())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task Get_MemberOfSeveralGroupsOnceActive_ReportsEveryDirectMembershipType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var groups = await CreateTypedGroupsAsync(host, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var member = await host.SendAsync(
            HttpMethod.Get,
            "Users/" + groups.Users[0],
            null,
            HttpStatusCode.OK,
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(
            ["direct", "direct"],
            member
                .GetProperty("groups")
                .EnumerateArray()
                .Select(group => group
                    .GetProperty("type")
                    .GetString())
                .ToArray());
    }

    // WHY: Deactivating and then reactivating the profile is one sequence; the contract is that typed members and
    // memberships let both changes pass at the next profile revision.
    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_DeactivationAndReactivationWithTypedMembers_AreAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Source);
        var groups = await CreateTypedGroupsAsync(host, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);
        await host.SendAsync(
            HttpMethod.Put,
            "Groups/" + groups.Team,
            Typed("Team", groups.Users, [groups.Inner]),
            HttpStatusCode.OK,
            Source,
            cancellationToken);

        // Act
        var deactivated = await host.ChangeAsync(admin, "entra", 1, false, cancellationToken);
        var reactivated = await host.ChangeAsync(admin, "entra", 2, true, cancellationToken);

        // Assert
        Assert.True(deactivated.Accepted);
        Assert.True(reactivated.Accepted);
    }

    /// <summary>
    ///     Creates three users, the group Inner, the group Team with two users and Inner as typed members, and the
    ///     group Crew with the first user.
    /// </summary>
    private static async Task<TypedGroups> CreateTypedGroupsAsync(
        ScimEntraRuleHost host,
        CancellationToken cancellationToken
    )
    {
        List<string> users = [];
        foreach (var name in new[] { "one", "two", "three" })
        {
            users.Add(
                await host.CreateAsync("Users", ScimEntraRuleHost.User(name, OneWork), Source, cancellationToken));
        }

        var inner = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Inner"), Source, cancellationToken);
        var team = await host.CreateAsync(
            "Groups",
            Typed("Team", [users[0], users[1]], [inner]),
            Source,
            cancellationToken);

        await host.CreateAsync("Groups", Typed("Crew", [users[0]], []), Source, cancellationToken);

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return new TypedGroups(users.ToArray(), inner, team);
    }

    private static string Typed(
        string name,
        IEnumerable<string> users,
        IEnumerable<string> groups
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.Group.Id },
            displayName = name,
            members = users
                .Select(value => new
                {
                    value,
                    type = "User",
                })
                .Concat(
                    groups.Select(value => new
                    {
                        value,
                        type = "Group",
                    }))
                .ToArray(),
        });

    private sealed record TypedGroups(
        string[] Users,
        string Inner,
        string Team
    );
}
