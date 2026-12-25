using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ReplaceAsync_DirectMemberDroppedFromTheDiamondRoot_KeepsTheRootIndirectAtTheNextRevision(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        db.ChangeTracker.QueryTrackingBehavior = tracking;
        var store = CreateStore(db);
        var diamond = await ArrangeDiamondAsync(store);

        // Act
        await ReplaceAsync(store, diamond.Root, Body("root", diamond.Left, diamond.Right));

        // Assert
        var indirect = await store.GetAsync(Scope, ScimMembershipValues.User, diamond.UserId, TestCancellationToken);
        Assert.NotNull(indirect);
        Assert.Equal("indirect", Groups(indirect)[diamond.Root]);
        Assert.Equal(diamond.UserRevision + 1, indirect.Revision);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ReplaceAsync_CycleThroughTheDiamondRoot_KeepsEverySurvivingPath(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        db.ChangeTracker.QueryTrackingBehavior = tracking;
        var store = CreateStore(db);
        var diamond = await ArrangeDiamondAsync(store);
        await ReplaceAsync(store, diamond.Root, Body("root", diamond.Left, diamond.Right));

        // Act
        await ReplaceAsync(store, diamond.Left, Body("left", diamond.Root));

        // Assert
        var surviving = await store.GetAsync(Scope, ScimMembershipValues.User, diamond.UserId, TestCancellationToken);
        Assert.NotNull(surviving);
        var groups = Groups(surviving);
        Assert.Equal("indirect", groups[diamond.Root]);
        Assert.Equal("indirect", groups[diamond.Left]);
        Assert.Equal("direct", groups[diamond.Right]);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DeleteAsync_LastDirectGroupOfTheCycle_RemovesEveryGroupOfTheUserInOneOperation(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        db.ChangeTracker.QueryTrackingBehavior = tracking;
        var store = CreateStore(db);
        var diamond = await ArrangeDiamondAsync(store);
        await ReplaceAsync(store, diamond.Root, Body("root", diamond.Left, diamond.Right));
        await ReplaceAsync(store, diamond.Left, Body("left", diamond.Root));

        // Act
        await store.DeleteAsync(Scope, ScimMembershipValues.Group, diamond.Right, null, TestCancellationToken);

        // Assert
        var final = await store.GetAsync(Scope, ScimMembershipValues.User, diamond.UserId, TestCancellationToken);
        Assert.NotNull(final);
        Assert.False(final.Resource.TryGetProperty("groups", out _));
        var remaining = await store.GetAsync(Scope, ScimMembershipValues.Group, diamond.Root, TestCancellationToken);
        Assert.NotNull(remaining);
        Assert.Equal(
            diamond.Left,
            Assert
                .Single(
                    remaining
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());

        var deletion = await db
            .Set<ScimJournalEntry>()
            .SingleAsync(r => r.ResourceId == diamond.Right && r.Operation == "delete", TestCancellationToken);

        var related = await db
            .Set<ScimJournalEntry>()
            .Where(r => r.OperationId == deletion.OperationId)
            .Select(r => r.ResourceId)
            .ToArrayAsync(TestCancellationToken);

        Assert.Contains(diamond.UserId, related);
        Assert.Contains(diamond.Root, related);
    }

    [Theory]
    [DatabaseLines("Device")]
    [DatabaseLines("EndpointApp")]
    public async Task GetAsync_DeviceResourceInANestedGroup_ListsTheTypedDirectAndIndirectGroups(
        int databaseLevel,
        int efLevel,
        string typeName
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = new EfScimStore<DbContext>(
            db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            devices: new ScimDeviceCredentialStore(endpoints: new PrearrangedTelemetry()),
            dataProtection: new ScimRetainedKeyRing());

        var device = await CreateAsync(store, ScimDeviceResourceTypes.Device, new JsonObject { ["active"] = true });
        var app = await CreateAsync(
            store,
            ScimDeviceResourceTypes.EndpointApp,
            new JsonObject
            {
                ["applicationName"] = "app",
                ["applicationType"] = "telemetry",
            });

        var inner = await CreateAsync(store, ScimMembershipValues.Group, Body("inner", device, app));
        var outer = await CreateAsync(store, ScimMembershipValues.Group, Body("outer", inner));
        var ids = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Device"] = device,
            ["EndpointApp"] = app,
        };

        // Act
        var snapshot = await store.GetAsync(
            Scope,
            ScimMembershipValues.DeviceTypes[typeName],
            ids[typeName],
            TestCancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        Assert.Equal("direct", Groups(snapshot)[inner]);
        Assert.Equal("indirect", Groups(snapshot)[outer]);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_NestedGroup_StagesTheDirectAndDerivedDeltasInTheJournaledOperation(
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
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var inner = await CreateAsync(store, ScimMembershipValues.Group, Body("inner", user));

        // Act
        var outer = await CreateAsync(store, ScimMembershipValues.Group, Body("outer", inner));

        // Assert
        var changes = mapper.Last;
        Assert.NotNull(changes);
        Assert.Contains(
            changes.Direct,
            delta => delta.Added && delta.Membership == new ScimMembershipPair(outer, inner, "Group"));

        Assert.Contains(
            changes.Derived,
            delta => delta.WasDirect is null
                && delta.IsDirect == false
                && delta.Membership == new ScimMembershipPair(outer, user, "User"));

        Assert.Contains(
            changes.OperationId,
            await db
                .Set<ScimJournalEntry>()
                .Where(r => r.ResourceId == user)
                .Select(r => r.OperationId)
                .ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MappingRejectsTheChange_RollsBackEveryEffect(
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
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var inner = await CreateAsync(store, ScimMembershipValues.Group, Body("inner", user));
        var outer = await CreateAsync(store, ScimMembershipValues.Group, Body("outer", inner));
        mapper.Reject = true;

        // Act
        var error = await Record.ExceptionAsync(() => ReplaceAsync(store, inner, Body("inner")));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var reload = Context(database, connection);
        var resource = await CreateStore(reload)
            .GetAsync(Scope, ScimMembershipValues.User, user, TestCancellationToken);

        Assert.NotNull(resource);
        Assert.Equal("indirect", Groups(resource)[outer]);
        Assert.NotNull(mapper.Last);
        Assert.DoesNotContain(
            mapper.Last.OperationId,
            await reload
                .Set<ScimJournalEntry>()
                .Select(r => r.OperationId)
                .ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_MemberAdded_StagesTheDirectDelta(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var mapping = new RecordingMapping();
        var store = MappedStore(db, mapping);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("group"));

        // Act
        await store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            AddValueMember(user),
            null,
            TestCancellationToken);

        // Assert
        Assert.NotNull(mapping.Last);
        Assert.Contains(
            mapping.Last.Direct,
            delta => delta.Added && delta.Membership == new ScimMembershipPair(group, user, "User"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_MemberAdditionReplayed_LeavesGroupUserJournalAndGraphUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var mapping = new RecordingMapping();
        var store = MappedStore(db, mapping);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("group"));
        var patch = AddValueMember(user);
        var first = await store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            patch,
            null,
            TestCancellationToken);

        var member = await store.GetAsync(Scope, ScimMembershipValues.User, user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        var journalCount = await db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken);

        var generation = await GraphRevisionAsync(db);
        mapping.Reject = true;

        // Act
        var replay = await store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            patch,
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(first.Revision, replay.Revision);
        Assert.True(JsonElement.DeepEquals(first.Resource, replay.Resource));
        await using var read = Context(database, connection);
        var reloaded = await CreateStore(read)
            .GetAsync(Scope, ScimMembershipValues.User, user, TestCancellationToken);

        Assert.NotNull(reloaded);
        Assert.Equal(member.Revision, reloaded.Revision);
        Assert.Equal("direct", Groups(reloaded)[group]);
        Assert.Equal(
            journalCount,
            await read
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(generation, await GraphRevisionAsync(db));
        Assert.Equal(
            1,
            await read
                .Set<ScimGroupMemberRecord>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RefOnlyEdgeReplacedByAnEquivalentReference_ReturnsMutability(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var edge = await ArrangeRefOnlyEdgeAsync(store);

        // Act
        var error = await Record.ExceptionAsync(() => PatchMembersAsync(
            store,
            edge.GroupId,
            SecondReference("replace", edge.UserId)));

        // Assert
        Assert.Equal(
            "mutability",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RefOnlyEdgeRemovedThenAddedAgain_TakesTheNewDisplayAtTheUsersSecondRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var edge = await ArrangeRefOnlyEdgeAsync(store);

        // Act
        await PatchMembersAsync(
            store,
            edge.GroupId,
            new JsonObject
            {
                ["op"] = "remove",
                ["path"] = "members",
            },
            SecondReference("add", edge.UserId));

        // Assert
        var actual = await store.GetAsync(Scope, ScimMembershipValues.Group, edge.GroupId, TestCancellationToken);
        Assert.NotNull(actual);
        Assert.Equal(
            "second",
            actual
                .Resource
                .GetProperty("members")[0]
                .GetProperty("display")
                .GetString());

        var subject = await store.GetAsync(Scope, ScimMembershipValues.User, edge.UserId, TestCancellationToken);
        Assert.NotNull(subject);
        Assert.Equal(2, subject.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_TwoOwnersAddTheSameSubjectConcurrently_KeepsBothDirectAffiliations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var anchor = database.CreateScimConnection();
        await anchor.OpenAsync(TestCancellationToken);
        await using var setup = Context(database, anchor);
        await setup.Database.EnsureCreatedAsync(TestCancellationToken);
        var user = await CreateAsync(
            CreateStore(setup),
            ScimMembershipValues.User,
            new JsonObject { ["userName"] = "subject" });

        var mapping = new HeldMapping();
        var contexts = new CaseContexts(database);

        async Task<string> AddGroupAsync(
            string name,
            IScimMembershipMapping<DbContext>[] mappings
        )
        {
            await using var connection = contexts.Connect();

            // WHY: The local function AddGroupAsync runs only inside this method, before limit is disposed.
            // ReSharper disable once AccessToDisposedClosure
            await connection.OpenAsync(TestCancellationToken);
            await using var db = contexts.Open(connection);

            return await CreateAsync(
                new EfScimStore<DbContext>(
                    db,
                    new ScimUserNamePreparation(),
                    TimeProvider.System,
                    [],
                    membershipMappings: mappings),
                ScimMembershipValues.Group,
                Body(name, user));
        }

        // Act
        // WHY: The first owner holds its write inside the mapping until the second owner has started; both then
        // commit against the same subject, which is the race the store must survive without losing an affiliation.
        var first = Task.Run(() => AddGroupAsync("first", [mapping]), TestCancellationToken);
        await mapping.Entered.Task.WaitAsync(TestCancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = Task.Run(
            () =>
            {
                started.SetResult();
                return AddGroupAsync("second", []);
            },
            TestCancellationToken);

        try
        {
            await started.Task.WaitAsync(TestCancellationToken);
        }
        finally
        {
            mapping.Release.TrySetResult();
        }

        var ids = await Task
            .WhenAll(first, second)
            .WaitAsync(TestCancellationToken);

        // Assert
        var subject = await CreateStore(setup)
            .GetAsync(Scope, ScimMembershipValues.User, user, TestCancellationToken);

        Assert.NotNull(subject);
        Assert.Equal(3, subject.Revision);
        Assert.All(ids, id => Assert.Equal("direct", Groups(subject)[id]));
    }

    private static EfScimStore<DbContext> MappedStore(
        DbContext db,
        RecordingMapping mapping
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, [], membershipMappings: [mapping]);

    private static Task<long> GraphRevisionAsync(
        DbContext db
    ) => db
        .Set<ScimMembershipGeneration>()
        .AsNoTracking()
        .Select(row => EF.Property<long>(row, "Revision"))
        .SingleAsync(TestCancellationToken);

    private static ImmutableArray<ScimPatchOperation> AddValueMember(
        string user
    ) => MemberPatch("add", user);

    private static ImmutableArray<ScimPatchOperation> MemberPatch(
        string kind,
        params string[] users
    )
    {
        var operation = new JsonObject
        {
            ["op"] = kind,
            ["path"] = "members",
            ["value"] = new JsonArray(
                users
                    .Select(id => new JsonObject { ["value"] = id })
                    .ToArray<JsonNode?>()),
        };

        var document = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimMessageUris.PatchOp),
            ["Operations"] = new JsonArray(operation),
        };

        return ScimPatchParser.Parse(JsonSerializer.SerializeToUtf8Bytes(document), ScimMembershipValues.Group);
    }

    private static async Task<Diamond> ArrangeDiamondAsync(
        EfScimStore<DbContext> store
    )
    {
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var left = await CreateAsync(store, ScimMembershipValues.Group, Body("left", user));
        var right = await CreateAsync(store, ScimMembershipValues.Group, Body("right", user));
        var root = await CreateAsync(store, ScimMembershipValues.Group, Body("root", left, right, user));
        var initial = await store.GetAsync(Scope, ScimMembershipValues.User, user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        RequireOutcome("direct", Groups(initial)[root]);

        return new Diamond(user, left, right, root, initial.Revision);
    }

    private static async Task<RefOnlyEdge> ArrangeRefOnlyEdgeAsync(
        EfScimStore<DbContext> store
    )
    {
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var body = Body("group");
        body["members"] = new JsonArray(
            new JsonObject
            {
                ["$ref"] = "Users/" + user,
                ["display"] = "first",
            });

        return new RefOnlyEdge(user, await CreateAsync(store, ScimMembershipValues.Group, body));
    }

    /// <summary>An operation on members with an absolute, equivalent reference to the user and a new display.</summary>
    private static JsonObject SecondReference(
        string op,
        string user
    ) => new()
    {
        ["op"] = op,
        ["path"] = "members",
        ["value"] = new JsonArray(
            new JsonObject
            {
                ["$ref"] = "https://scim.example/scim/v1/Users/" + user,
                ["display"] = "second",
            }),
    };

    private static Task<ScimResourceSnapshot> PatchMembersAsync(
        EfScimStore<DbContext> store,
        string group,
        params JsonNode[] operations
    )
    {
        var document = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimMessageUris.PatchOp),
            ["Operations"] = new JsonArray(operations),
        };

        return store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            ScimPatchParser.Parse(JsonSerializer.SerializeToUtf8Bytes(document), ScimMembershipValues.Group),
            null,
            TestCancellationToken);
    }

    /// <summary>A user directly in left, right and root, with root holding left and right.</summary>
    private sealed record Diamond(
        string UserId,
        string Left,
        string Right,
        string Root,
        long UserRevision
    );

    /// <summary>A user and a group whose only edge names the user by a relative reference.</summary>
    private sealed record RefOnlyEdge(
        string UserId,
        string GroupId
    );
}
