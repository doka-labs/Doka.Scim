namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAndDeleteAsync_UnregisteredCollection_WritesNoDeliveryMessage(
        int databaseLevel,
        int efLevel,
        bool releaseEmployees
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var collections = new ReleasedCollections(releaseEmployees);
        var store = sandbox.Store(db, collections.Profile);

        // Act
        var foreignId = await ReleasedCollections.CreateAsync(
            store,
            collections.Other,
            "unreleased",
            TestCancellationToken);

        await store.DeleteAsync(Scope, collections.Other, foreignId, null, TestCancellationToken);

        // Assert
        Assert.Empty(
            await db
                .Set<ScimDeliveryMessage>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task DispatchAsync_RegisteredAndUnregisteredCollectionWrites_ReleasesOnlyTheRegisteredCollection(
        int databaseLevel,
        int efLevel,
        bool releaseEmployees
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var collections = new ReleasedCollections(releaseEmployees);
        var store = sandbox.Store(db, collections.Profile);
        var foreignId = await ReleasedCollections.CreateAsync(
            store,
            collections.Other,
            "unreleased",
            TestCancellationToken);

        await store.DeleteAsync(Scope, collections.Other, foreignId, null, TestCancellationToken);
        var selectedId = await ReleasedCollections.CreateAsync(
            store,
            collections.Selected,
            "released",
            TestCancellationToken);

        var receiver = new Receiver();
        var dispatcher = sandbox.Dispatch(db, collections.Profile, receiver);

        // Act
        var first = await dispatcher.DispatchAsync(TestCancellationToken);
        var drained = await dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, first);
        Assert.Equal(ScimDeliveryProgress.Idle, drained);
        var operation = Assert.Single(receiver.Calls);
        Assert.Equal((collections.Selected.Name, selectedId), (operation.ResourceType, operation.ResourceId));
        Assert.Equal("released", Assert.Single(receiver.Labels));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_BeforeDispatch_KeepsTheCommittedCreatePayloadLimitedToReleasedFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var profile = CreateProfile();
        var store = sandbox.Store(db, profile);
        var receiver = new Receiver();
        var created = await store.CreateUserAsync(
            Scope,
            new ScimUserCreate("alice", "hidden", "original", false),
            TestCancellationToken);

        // Act
        await store.DeleteAsync(Scope, ScimIdentityResourceTypes.User, created.Id, null, TestCancellationToken);

        // Assert
        var original = await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .OrderBy(row => row.Sequence)
            .FirstAsync(TestCancellationToken);

        Assert.Empty(receiver.Calls);
        Assert.DoesNotContain(
            "hidden",
            Assert.IsType<string>(original.Payload, exactMatch: false),
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            "alice",
            Assert.IsType<string>(original.Payload, exactMatch: false),
            StringComparison.Ordinal);

        Assert.Contains(
            "original",
            Assert.IsType<string>(original.Payload, exactMatch: false),
            StringComparison.Ordinal);

        Assert.NotEmpty(original.OperationId);
    }

    // WHY: Draining the create and the delete of one user is one sequence; the contract is that both arrive in
    // causal order with the committed released revision and that payloads are dropped only after acknowledgement.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CreateThenDelete_DeliversInCausalOrderAndDropsPayloadsAfterAcknowledgement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var profile = CreateProfile();
        var store = sandbox.Store(db, profile);
        var created = await store.CreateUserAsync(
            Scope,
            new ScimUserCreate("alice", "hidden", "original", false),
            TestCancellationToken);

        await store.DeleteAsync(Scope, ScimIdentityResourceTypes.User, created.Id, null, TestCancellationToken);
        var receiver = new Receiver();
        await using var work = sandbox.Open();
        var dispatch = sandbox.Dispatch(work, profile, receiver);

        // Act
        var first = await dispatch.DispatchAsync(TestCancellationToken);
        var second = await dispatch.DispatchAsync(TestCancellationToken);
        var drained = await dispatch.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, first);
        Assert.Equal(ScimDeliveryProgress.Confirmed, second);
        Assert.Equal(ScimDeliveryProgress.Idle, drained);
        Assert.Equal(
            [1L, 2L],
            receiver
                .Calls
                .Select(call => call.Sequence)
                .ToArray());

        Assert.False(receiver.Calls[0].Deleted);
        Assert.True(receiver.Calls[1].Deleted);
        Assert.Equal(["original", null], receiver.Labels.ToArray());
        Assert.All(
            await db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken),
            item => Assert.Null(item.Payload));

        Assert.True(
            (await db
                .Set<ScimDeliveryStreamRecord>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Tombstoned);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_HostMappingFails_RollsBackResourceAndDurableTaskTogether(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var profile = CreateProfile();
        var store = new EfScimStore<TestDb>(
            db,
            new ScimUserNamePreparation(),
            sandbox.Clock,
            [],
            [new ScimDeliveryMapping<TestDb>(profile), new FailingMapping()]);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateUserAsync(
            Scope,
            new ScimUserCreate("alice"),
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(
            0,
            await db
                .Set<ScimDeliveryMessage>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            0,
            await db
                .Set<ScimDeliveryStreamRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            0,
            await db
                .Set<ScimUser>()
                .CountAsync(TestCancellationToken));
    }

    // WHY: Dispatching twice without a grant is one sequence; the contract is that the first message blocks
    // permanently while the later message stays pending behind it with its payload kept.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MissingGrant_PermanentlyBlocksAndPreservesCausalSequenceAndPayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var profile = CreateProfile();
        var store = sandbox.Store(db, profile);
        var alice = await store.CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);
        await store.DeleteAsync(Scope, ScimIdentityResourceTypes.User, alice.Id, null, TestCancellationToken);
        var receiver = new Receiver { Authorized = false };
        var worker = sandbox.Dispatch(db, profile, receiver);

        // Act
        var blocked = await worker.DispatchAsync(TestCancellationToken);
        var repeated = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, blocked);
        Assert.Equal(ScimDeliveryProgress.Idle, repeated);
        Assert.Empty(receiver.Calls);
        var rows = await db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .OrderBy(row => row.Sequence)
            .ToArrayAsync(TestCancellationToken);

        Assert.Equal(ScimDeliveryState.Blocked, rows[0].State);
        Assert.Equal(ScimDeliveryState.Pending, rows[1].State);
        Assert.NotNull(rows[0].Payload);
    }

    /// <summary>The user collection and an employee collection sharing its schema, one of them released.</summary>
    private sealed class ReleasedCollections
    {
        public ReleasedCollections(
            bool releaseEmployees
        )
        {
            var user = ScimIdentityResourceTypes.User;
            var employee = new ScimResourceTypeDefinition("Employee", "/Employees", user.BaseSchema, user.Extensions);
            Selected = releaseEmployees
                ? employee
                : user;

            Other = releaseEmployees
                ? user
                : employee;

            Profile = new ScimDeliveryProfile(
                "tenant",
                "idp",
                "app",
                "labels",
                1,
                Selected,
                [new ScimFilterPath(null, "displayName", null)]);
        }

        public ScimResourceTypeDefinition Selected { get; }

        public ScimResourceTypeDefinition Other { get; }

        public ScimDeliveryProfile Profile { get; }

        public static async Task<string> CreateAsync(
            EfScimStore<TestDb> store,
            ScimResourceTypeDefinition type,
            string label,
            CancellationToken cancellationToken
        )
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                    userName = label,
                    displayName = label,
                });

            var result = await store.CreateAsync(
                Scope,
                type,
                ScimResourceInputValidator.Parse(body, type),
                cancellationToken);

            return Assert.IsType<string>(
                result
                    .Resource
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);
        }
    }
}
