using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MemberRemovedFromANestedGroup_StagesTheRemovedEdgeAndBothRemovedPairs(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var mapper = new RecordingMapping();
        var store = MappedStore(db, mapper);
        var (user, inner, outer) = await NestAsync(store);

        // Act
        await ReplaceAsync(store, inner, Body("inner"));

        // Assert
        var changes = Changes(mapper);
        Assert.Equal(
            new ScimMembershipEdgeChange(new ScimMembershipPair(inner, user, "User"), false),
            Assert.Single(changes.Direct));

        HashSet<ScimMembershipReachabilityChange> derived =
        [
            new(new ScimMembershipPair(inner, user, "User"), true, null),
            new(new ScimMembershipPair(outer, user, "User"), false, null),
        ];

        Assert.Equal(derived, changes.Derived.ToHashSet());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_GroupBetweenAUserAndItsParent_StagesEveryRemovedEdgeAndPair(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var mapper = new RecordingMapping();
        var store = MappedStore(db, mapper);
        var (user, inner, outer) = await NestAsync(store);

        // Act
        await store.DeleteAsync(Scope, ScimMembershipValues.Group, inner, null, TestCancellationToken);

        // Assert
        var changes = Changes(mapper);
        HashSet<ScimMembershipEdgeChange> direct =
        [
            new(new ScimMembershipPair(inner, user, "User"), false),
            new(new ScimMembershipPair(outer, inner, "Group"), false),
        ];

        Assert.Equal(direct, changes.Direct.ToHashSet());

        Assert.Contains(
            new ScimMembershipReachabilityChange(new ScimMembershipPair(outer, user, "User"), false, null),
            changes.Derived);

        Assert.All(changes.Derived, change => Assert.Null(change.IsDirect));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_DirectMemberThatStaysReachable_StagesTheChangeFromDirectToIndirect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var mapper = new RecordingMapping();
        var store = MappedStore(db, mapper);
        var (user, inner, outer) = await NestAsync(store);
        await ReplaceAsync(store, outer, Body("outer", inner, user));

        // Act
        await ReplaceAsync(store, outer, Body("outer", inner));

        // Assert
        var changes = Changes(mapper);
        Assert.Equal(
            new ScimMembershipReachabilityChange(new ScimMembershipPair(outer, user, "User"), true, false),
            Assert.Single(changes.Derived));
    }

    private static ScimMembershipChangeSet Changes(
        RecordingMapping mapper
    ) => mapper.Last ?? throw new InvalidOperationException("The mapping received no membership change.");

    /// <summary>Creates a user in an inner group that an outer group contains.</summary>
    private static async Task<(string User, string Inner, string Outer)> NestAsync(
        EfScimStore<DbContext> store
    )
    {
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var inner = await CreateAsync(store, ScimMembershipValues.Group, Body("inner", user));
        var outer = await CreateAsync(store, ScimMembershipValues.Group, Body("outer", inner));

        return (user, inner, outer);
    }
}
