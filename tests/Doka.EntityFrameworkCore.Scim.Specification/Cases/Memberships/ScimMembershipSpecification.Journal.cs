using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    private const int BatchCrossingMembers = 129;

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_GroupRenamedUnderAReleasingPolicy_JournalsOnlyTheReleasedDisplayOfItsMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = ReleasingStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("before", user));

        // Act
        await ReplaceAsync(store, group, Body("after", user));

        // Assert
        var entry = await db
            .Set<ScimJournalEntry>()
            .SingleAsync(r => r.ResourceId == user && r.Revision == 3, TestCancellationToken);

        Assert.Equal("groups groups.display", entry.ChangedAttributes);
        Assert.NotNull(entry.ReleasedValues);
        using var values = JsonDocument.Parse(entry.ReleasedValues);
        var displayed = Assert.Single(values.RootElement.EnumerateObject());
        Assert.Equal("groups.display", displayed.Name);
        Assert.Equal(
            "before",
            displayed
                .Value
                .GetProperty("Before")[0]
                .GetString());

        Assert.Equal(
            "after",
            displayed
                .Value
                .GetProperty("After")[0]
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_MemberUnderAReleasingPolicy_JournalsTheReleasedMemberValueOfItsGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = ReleasingStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("before", user));
        await ReplaceAsync(store, group, Body("after", user));

        // Act
        await store.DeleteAsync(Scope, ScimMembershipValues.User, user, null, TestCancellationToken);

        // Assert
        var removed = await db
            .Set<ScimJournalEntry>()
            .SingleAsync(r => r.ResourceId == group && r.Operation == "membership", TestCancellationToken);

        Assert.NotNull(removed.ReleasedValues);
        using var removedValues = JsonDocument.Parse(removed.ReleasedValues);
        var member = Assert.Single(removedValues.RootElement.EnumerateObject());
        Assert.Equal("members.value", member.Name);
        Assert.Equal(
            user,
            member
                .Value
                .GetProperty("Before")[0]
                .GetString());

        Assert.Equal(
            JsonValueKind.Null,
            member.Value.GetProperty("After")
                .ValueKind);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_GroupWithMoreMembersThanOneBatchRenamed_JournalsEveryMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = ReleasingStore(db);
        var members = new string[BatchCrossingMembers];
        for (var index = 0; index < members.Length; index++)
        {
            members[index] = await CreateAsync(
                store,
                ScimMembershipValues.User,
                new JsonObject { ["userName"] = FormattableString.Invariant($"subject-{index}") });
        }

        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("before", members));

        // Act
        await ReplaceAsync(store, group, Body("after", members));

        // Assert
        var history = await db
            .Set<ScimJournalEntry>()
            .Where(row => row.Operation == "membership" && row.Revision == 3)
            .ToDictionaryAsync(row => row.ResourceId, row => row.ReleasedValues ?? "", TestCancellationToken);

        Assert.Equal(members.Length, history.Count);
        Assert.All(
            members,
            member =>
            {
                using var values = JsonDocument.Parse(history[member]);
                var display = values.RootElement.GetProperty("groups.display");
                Assert.Equal(
                    "before",
                    Assert
                        .Single(
                            display
                                .GetProperty("Before")
                                .EnumerateArray())
                        .GetString());

                Assert.Equal(
                    "after",
                    Assert
                        .Single(
                            display
                                .GetProperty("After")
                                .EnumerateArray())
                        .GetString());
            });
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_NestedGroup_JournalsTheParentMembersAndTheUserGroupsInOneOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = ReleasingStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var retained = await CreateAsync(store, ScimMembershipValues.Group, Body("retained"));
        var child = await CreateAsync(store, ScimMembershipValues.Group, Body("child", user));
        var parent = await CreateAsync(store, ScimMembershipValues.Group, Body("parent", retained, child));

        // Act
        await store.DeleteAsync(Scope, ScimMembershipValues.Group, child, null, TestCancellationToken);

        // Assert
        var operation = await db
            .Set<ScimJournalEntry>()
            .Where(row => row.ResourceId == child && row.Operation == "delete")
            .Select(row => row.OperationId)
            .SingleAsync(TestCancellationToken);

        var dependent = await db
            .Set<ScimJournalEntry>()
            .Where(row => row.OperationId == operation && row.Operation == "membership")
            .ToDictionaryAsync(row => row.ResourceId, TestCancellationToken);

        Assert.Equal(2, dependent.Count);
        using var parentChanges = JsonDocument.Parse(dependent[parent].ReleasedValues ?? "");
        var members = parentChanges.RootElement.GetProperty("members.value");
        Assert.Equal(
            [retained, child],
            members
                .GetProperty("Before")
                .EnumerateArray()
                .Select(item => item.GetString()));

        Assert.Equal(
            retained,
            Assert
                .Single(
                    members
                        .GetProperty("After")
                        .EnumerateArray())
                .GetString());

        using var userChanges = JsonDocument.Parse(dependent[user].ReleasedValues ?? "");
        var groups = userChanges.RootElement.GetProperty("groups.display");
        Assert.Equal(
            ["child", "parent"],
            groups
                .GetProperty("Before")
                .EnumerateArray()
                .Select(item => item.GetString())
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            JsonValueKind.Null,
            groups.GetProperty("After")
                .ValueKind);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_NestedParentRenamed_JournalsTheIndirectUserWithoutTrackingAffiliations(
        int databaseLevel,
        int efLevel,
        bool releaseValues
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var nest = await ArrangeNestedRenameAsync(database, connection, removeEmptyBranch: false);
        await using var writer = new RenameWriter(database, connection, nest.Nested, releaseValues);

        // Act
        await ReplaceAsync(writer.Store, nest.Parent, Body("after", nest.Child));

        // Assert
        Assert.Equal(0, writer.TrackedAffiliations);
        Assert.False(writer.TrackedNestedGroup);
        Assert.Equal(releaseValues, writer.ReadPriorGroups());
        var journal = await writer.UserJournalAsync(nest);
        Assert.Equal("groups groups.display", journal.ChangedAttributes);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_NestedParentRenamedAndEmptyBranchRemoved_LeavesTheNestedGroupUntracked(
        int databaseLevel,
        int efLevel,
        bool releaseValues
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var nest = await ArrangeNestedRenameAsync(database, connection, removeEmptyBranch: true);
        await using var writer = new RenameWriter(database, connection, nest.Nested, releaseValues);

        // Act
        await ReplaceAsync(writer.Store, nest.Parent, Body("after", nest.Child));

        // Assert
        Assert.False(writer.TrackedNestedGroup);
        Assert.Equal(releaseValues, writer.ReadPriorGroups());
        var journal = await writer.UserJournalAsync(nest);
        Assert.Equal("groups groups.display", journal.ChangedAttributes);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_NestedParentRenamedWithoutAReleasingPolicy_JournalsNoValues(
        int databaseLevel,
        int efLevel,
        bool removeEmptyBranch
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var nest = await ArrangeNestedRenameAsync(database, connection, removeEmptyBranch);
        await using var writer = new RenameWriter(database, connection, nest.Nested, releaseValues: false);

        // Act
        await ReplaceAsync(writer.Store, nest.Parent, Body("after", nest.Child));

        // Assert
        var journal = await writer.UserJournalAsync(nest);
        Assert.Null(journal.ReleasedValues);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_NestedParentRenamedUnderAReleasingPolicy_JournalsEveryPriorAndRenamedGroupName(
        int databaseLevel,
        int efLevel,
        bool removeEmptyBranch
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var nest = await ArrangeNestedRenameAsync(database, connection, removeEmptyBranch);
        await using var writer = new RenameWriter(database, connection, nest.Nested, releaseValues: true);

        // Act
        await ReplaceAsync(writer.Store, nest.Parent, Body("after", nest.Child));

        // Assert
        var journal = await writer.UserJournalAsync(nest);
        Assert.NotNull(journal.ReleasedValues);
        using var values = JsonDocument.Parse(journal.ReleasedValues);
        var names = values.RootElement.GetProperty("groups.display");
        var priorNames = names
            .GetProperty("Before")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();

        var renamedNames = names
            .GetProperty("After")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();

        Assert.Equal(["before", "child", "nested"], priorNames.Order(StringComparer.Ordinal));
        Assert.Equal(
            [("before", "after"), ("child", "child"), ("nested", "nested")],
            priorNames
                .Zip(renamedNames)
                .Order());
    }

    private static EfScimStore<DbContext> ReleasingStore(
        DbContext db
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, [], journalPolicy: new ReleaseGroupNames());

    /// <summary>
    /// Builds the nesting; with an empty branch the parent also holds an empty group the rename drops.
    /// </summary>
    private static async Task<NestedRename> ArrangeNestedRenameAsync(
        ScimTestDatabase database,
        DbConnection connection,
        bool removeEmptyBranch
    )
    {
        await using var setup = Context(database, connection);
        var original = CreateStore(setup);
        var user = await CreateAsync(original, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var nested = await CreateAsync(original, ScimMembershipValues.Group, Body("nested", user));
        var child = await CreateAsync(original, ScimMembershipValues.Group, Body("child", nested));
        string[] members = [child];
        if (removeEmptyBranch)
        {
            members = [child, await CreateAsync(original, ScimMembershipValues.Group, Body("empty"))];
        }

        var parent = await CreateAsync(original, ScimMembershipValues.Group, Body("before", members));
        var before = await original.GetAsync(Scope, ScimMembershipValues.User, user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        return new NestedRename(user, nested, child, parent, before.Revision);
    }

    /// <summary>A user in a nested group inside a child group inside the parent that the case renames.</summary>
    private sealed record NestedRename(
        string UserId,
        string Nested,
        string Child,
        string Parent,
        long UserRevision
    );

    /// <summary>
    /// A writing context that counts the affiliations it tracks, notes whether it tracks the nested group and records
    /// the SQL it reads.
    /// </summary>
    private sealed class RenameWriter : IAsyncDisposable
    {
        private readonly DbContext _context;
        private readonly ScimQueryObserver _observer = new();

        internal RenameWriter(
            ScimTestDatabase database,
            DbConnection connection,
            string nested,
            bool releaseValues
        )
        {
            _context = new DbContext(
                database
                    .UseHost(new DbContextOptionsBuilder(), connection)
                    .UseScimStore("Member_")
                    .AddInterceptors(_observer)
                    .Options);

            _context.ChangeTracker.Tracked += (_, change) =>
            {
                if (change.Entry.Entity is ScimGroupAffiliationRecord)
                {
                    TrackedAffiliations++;
                }

                if (change.Entry.Entity is ScimResourceRecord resource
                    && resource.Id == nested)
                {
                    TrackedNestedGroup = true;
                }
            };

            ScimJournalPolicy? policy = releaseValues
                ? new ReleaseGroupNames()
                : null;

            Store = new EfScimStore<DbContext>(
                _context,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                journalPolicy: policy);
        }

        internal EfScimStore<DbContext> Store { get; }

        internal int TrackedAffiliations { get; private set; }

        internal bool TrackedNestedGroup { get; private set; }

        public ValueTask DisposeAsync() => _context.DisposeAsync();

        internal bool ReadPriorGroups() => _observer.Reads.Any(sql => sql.Contains(
            "SCIM membership journal prior groups",
            StringComparison.Ordinal));

        internal Task<ScimJournalEntry> UserJournalAsync(
            NestedRename nest
        ) => _context
            .Set<ScimJournalEntry>()
            .SingleAsync(
                row => row.ResourceId == nest.UserId && row.Revision == nest.UserRevision + 1,
                TestCancellationToken);
    }
}
