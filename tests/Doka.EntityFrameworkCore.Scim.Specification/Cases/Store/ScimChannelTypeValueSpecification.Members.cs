namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelTypeValueSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_GroupOfAChannelGrantedUserMembers_KeepsTheGroupMembers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = MemberFields();
        var (group, nested, bob) = await MixedGroupAsync(host, fields, cancellationToken);

        // Act
        await GroupWriteAsync(host, fields, "m", group, Members(("User", bob)), cancellationToken);

        // Assert
        Assert.Equal(
            new[] { "Group=" + nested, "User=" + bob }.Order(StringComparer.Ordinal),
            await StoredMembersAsync(host, fields, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_GroupOfAChannelGrantedEveryMember_ReplacesEveryMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = MemberFields();
        var (group, _, bob) = await MixedGroupAsync(host, fields, cancellationToken);

        // Act
        await GroupWriteAsync(host, fields, "all", group, Members(("User", bob)), cancellationToken);

        // Assert
        Assert.Equal(["User=" + bob], await StoredMembersAsync(host, fields, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ValueOnlyUserMemberOfAChannelGrantedUserMembers_KeepsTheGroupMembers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = MemberFields();
        var (group, nested, bob) = await MixedGroupAsync(host, fields, cancellationToken);

        // Act
        await GroupWriteAsync(host, fields, "m", group, $$"""[{"value":"{{bob}}"}]""", cancellationToken);

        // Assert
        Assert.Equal(
            new[] { "Group=" + nested, "User=" + bob }.Order(StringComparer.Ordinal),
            await StoredMembersAsync(host, fields, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ValueOnlyGroupMemberFromAChannelGrantedUserMembers_IsDenied(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = MemberFields();
        var (group, nested, bob) = await MixedGroupAsync(host, fields, cancellationToken);
        var other = await GroupWriteAsync(host, fields, "all", null, Members(), cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => GroupWriteAsync(
            host,
            fields,
            "m",
            group,
            $$"""[{"value":"{{bob}}"},{"value":"{{nested}}"},{"value":"{{other}}"}]""",
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ValueOnlyUserMemberFromAChannelGrantedUserMembers_CreatesTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = MemberFields();
        var (_, _, bob) = await MixedGroupAsync(host, fields, cancellationToken);

        // Act
        var group = await GroupWriteAsync(host, fields, "m", null, $$"""[{"value":"{{bob}}"}]""", cancellationToken);

        // Assert
        Assert.Equal(["User=" + bob], await StoredMembersAsync(host, fields, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ValueOnlyGroupMemberFromAChannelGrantedUserMembers_IsDenied(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = MemberFields();
        var (_, nested, bob) = await MixedGroupAsync(host, fields, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => GroupWriteAsync(
            host,
            fields,
            "m",
            null,
            $$"""[{"value":"{{bob}}"},{"value":"{{nested}}"}]""",
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    /// <summary>Channel all reads and writes every field; channel m reads and writes the name and the user members of groups.</summary>
    private static ScimTestChannelFields MemberFields() => new ScimTestChannelFields()
        .With("all", ["*"])
        .WithGrants("m", ["displayName", "members[type eq \"User\"]"], ["displayName", "members[type eq \"User\"]"]);

    /// <summary>Stores a group with alice and a nested group as members, and bob outside it.</summary>
    private static async Task<(string Group, string Nested, string Bob)> MixedGroupAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        CancellationToken cancellationToken
    )
    {
        var alice = await CreateAsync(host, fields, Alice, cancellationToken);
        var bob = await CreateAsync(host, fields, Bob, cancellationToken);
        var nested = await GroupWriteAsync(host, fields, "all", null, Members(), cancellationToken);
        var group = await GroupWriteAsync(
            host,
            fields,
            "all",
            null,
            Members(("User", alice), ("Group", nested)),
            cancellationToken);

        return (group, nested, bob);
    }

    /// <summary>Creates a group for a null <paramref name="id" />, otherwise replaces it; returns its id.</summary>
    private static async Task<string> GroupWriteAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string channel,
        string? id,
        string members,
        CancellationToken cancellationToken
    )
    {
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"{{id ?? "Group"}}",
            "members":{{members}}}
            """;

        var input = ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), ScimIdentityResourceTypes.Group);
        var scope = ScimChannelHarness.Scope(fields, channel);
        await using var write = host.Provider.CreateAsyncScope();
        var service = write.ServiceProvider.GetRequiredService<IScimResourceService>();

        var written = id is null
            ? await service.CreateAsync(scope, ScimIdentityResourceTypes.Group, input, cancellationToken)
            : await service.ReplaceAsync(scope, ScimIdentityResourceTypes.Group, id, input, null, cancellationToken);

        return ScimChannelHarness.Id(written);
    }

    private static async Task<string[]> StoredMembersAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string group,
        CancellationToken cancellationToken
    )
    {
        await using var read = host.Provider.CreateAsyncScope();
        var stored = await read
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(
                    ScimChannelHarness.Scope(fields, "all"),
                    ScimIdentityResourceTypes.Group,
                    group,
                    cancellationToken)
            ?? throw new InvalidOperationException("The arranged group is missing.");

        return stored.Resource.TryGetProperty("members", out var members)
            ? members
                .EnumerateArray()
                .Select(member => (member.TryGetProperty("type", out var type)
                        ? type.GetString()
                        : "none")
                    + "="
                    + member
                        .GetProperty("value")
                        .GetString())
                .Order(StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : [];
    }

    private static string Members(
        params (string Type, string Id)[] members
    ) => "["
        + string.Join(",", members.Select(member => $$"""{"type":"{{member.Type}}","value":"{{member.Id}}"}"""))
        + "]";
}
