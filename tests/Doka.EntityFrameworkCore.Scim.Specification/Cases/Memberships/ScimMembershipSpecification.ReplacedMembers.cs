using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The edges a membership mapping receives when a request replaces the whole member list.</summary>
public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task WriteAsync_MemberListReplaced_StagesExactlyTheRemovedAndTheAddedEdge(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var mapping = new RecordingMapping();
        var store = MappedStore(db, mapping);
        var users = await CreateMembersAsync(store);
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("group", users[0], users[1]));

        // Act
        await WriteMembersAsync(store, group, patch, users[1], users[2]);

        // Assert
        Assert.NotNull(mapping.Last);
        Assert.Equal(
            new HashSet<(bool, string)>
            {
                (false, users[0]),
                (true, users[2]),
            },
            mapping
                .Last
                .Direct
                .Select(delta => (delta.Added, delta.Membership.SubjectId))
                .ToHashSet());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task WriteAsync_SameMemberListReplacedAgain_CallsTheMappingNoFurtherTime(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var mapping = new RecordingMapping();
        var store = MappedStore(db, mapping);
        var users = await CreateMembersAsync(store);
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("group", users[0], users[1]));
        await WriteMembersAsync(store, group, patch, users[1], users[2]);
        var calls = mapping.Calls;

        // Act
        await WriteMembersAsync(store, group, patch, users[1], users[2]);

        // Assert
        Assert.Equal(calls, mapping.Calls);
    }

    private static async Task<string[]> CreateMembersAsync(
        EfScimStore<DbContext> store
    )
    {
        List<string> ids = [];
        foreach (var name in new[] { "a", "b", "c" })
        {
            ids.Add(await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = name }));
        }

        return ids.ToArray();
    }

    private static Task<ScimResourceSnapshot> WriteMembersAsync(
        EfScimStore<DbContext> store,
        string group,
        bool patch,
        params string[] members
    ) => patch
        ? store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            MemberPatch("replace", members),
            null,
            TestCancellationToken)
        : ReplaceAsync(store, group, Body("group", members));
}
