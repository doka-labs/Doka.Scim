using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GroupOfUsersOnly_ReadsNoPriorAffiliations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = ObservedContext(database, connection, observer);
        var store = CreateStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        observer.Reads.Clear();

        // Act
        await CreateAsync(store, ScimMembershipValues.Group, Body("child", user));

        // Assert
        Assert.DoesNotContain(observer.Reads, PriorAffiliationRead);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GroupNestingAGroup_ReadsNoPriorAffiliationsAndMakesTheUserIndirect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = ObservedContext(database, connection, observer);
        var store = CreateStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var child = await CreateAsync(store, ScimMembershipValues.Group, Body("child", user));
        observer.Reads.Clear();

        // Act
        var parent = await CreateAsync(store, ScimMembershipValues.Group, Body("parent", child));

        // Assert
        Assert.DoesNotContain(observer.Reads, PriorAffiliationRead);
        var member = await store.GetAsync(Scope, ScimMembershipValues.User, user, TestCancellationToken);
        Assert.NotNull(member);
        Assert.Equal("indirect", Groups(member)[parent]);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SeveralOperationsOnMembers_FetchesTheExistingTargetsOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = ObservedContext(database, connection, observer);
        var store = CreateStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var other = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "other" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("before"));
        observer.Reads.Clear();
        var packet = $$"""
            {"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[
              {"op":"add","path":"members",
               "value":[{"value":"{{user}}","type":"User"},{"value":"{{other}}","type":"User"}]},
              {"op":"replace","path":"displayName","value":"after"}]}
            """;

        // Act
        var result = await store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            ScimPatchParser.Parse(Encoding.UTF8.GetBytes(packet), ScimMembershipValues.Group),
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            new[] { user, other },
            result
                .Resource
                .GetProperty("members")
                .EnumerateArray()
                .Select(item => item
                    .GetProperty("value")
                    .GetString()));

        // WHY: The membership graph reads the same table to traverse the groups and to coordinate the save; only the
        // store's own batch loads the targets.
        Assert.Single(
            observer.Reads,
            sql => sql.Contains(ScimMembershipRepository.ResourceBatchTag, StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EmptyGroup_ReadsNoPreviousMembershipsAndJournalsTheCreation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = ObservedContext(database, connection, observer);

        // Act
        var id = await CreateAsync(CreateStore(db), ScimMembershipValues.Group, Body("new group"));

        // Assert
        var members = "FROM " + database.QuoteIdentifier("Member_ScimGroupMembers");
        Assert.DoesNotContain(observer.Reads, sql => sql.Contains(members, StringComparison.Ordinal));
        Assert.True(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(row => row.ResourceId == id && row.Operation == "create", TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteSqlRawAsync_EdgeMovedToAMemberOfAnotherInventory_ViolatesAForeignKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var foreign = await CreateAsync(
            store,
            ScimMembershipValues.User,
            new JsonObject { ["userName"] = "foreign" },
            new ScimProvisioningScope("other", "feed", "actor"));

        await CreateAsync(store, ScimMembershipValues.Group, Body("group", user));
        var edge = await db
            .Set<ScimGroupMemberRecord>()
            .SingleAsync(TestCancellationToken);

        var other = await db
            .Set<ScimResourceRecord>()
            .SingleAsync(row => row.Id == foreign, TestCancellationToken);

        var quote = database.QuoteIdentifier;
        var alter = $"UPDATE {quote("Member_ScimGroupMembers")} SET {quote("MemberKey")} = {{0}} "
            + $"WHERE {quote("InventoryDigest")} = {{1}} AND {quote("GroupKey")} = {{2}}";

        // Act
        var error = await Record.ExceptionAsync(() => db.Database.ExecuteSqlRawAsync(
            alter,
            [other.StorageKey, edge.InventoryDigest, edge.GroupKey],
            TestCancellationToken));

        // Assert
        Assert.True(database.IsForeignKeyViolation(Assert.IsType<DbException>(error, exactMatch: false)));
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_DirectlyEditedTrackedEdge_ThrowsAndKeepsTheStoredEdge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("group", user));
        var edge = await db
            .Set<ScimGroupMemberRecord>()
            .SingleAsync(TestCancellationToken);

        edge.Display = "unauthorized";

        // Act
        var error = await Record.ExceptionAsync(() => db.SaveChangesAsync(TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var clean = Context(database, connection);
        var snapshot = await CreateStore(clean)
            .GetAsync(Scope, ScimMembershipValues.Group, group, TestCancellationToken);

        Assert.NotNull(snapshot);
        Assert.False(
            Assert
                .Single(
                    snapshot
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray())
                .TryGetProperty("display", out _));
    }

    // WHY: Graph reports what an addition gains, so no stored affiliation is read to decide it.
    private static bool PriorAffiliationRead(
        string sql
    ) => sql.Contains("SCIM prior membership projection", StringComparison.Ordinal);

    private static DbContext ObservedContext(
        ScimTestDatabase database,
        DbConnection connection,
        ScimQueryObserver observer
    ) => new(
        database
            .UseHost(new DbContextOptionsBuilder(), connection)
            .UseScimStore("Member_")
            .AddInterceptors(observer)
            .Options);
}
