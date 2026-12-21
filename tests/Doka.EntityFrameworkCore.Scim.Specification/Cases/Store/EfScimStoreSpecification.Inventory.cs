namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_CreatedInactiveUser_ReturnsEveryStoredField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var user = await rig.Store.CreateUserAsync(
            EfScimStoreValues.Scope,
            EfScimStoreValues.Alice,
            TestCancellationToken);

        rig.Db.ChangeTracker.Clear();

        // Act
        var read = await rig.Store.GetUserAsync(EfScimStoreValues.Scope, user.Id, TestCancellationToken);

        // Assert
        Assert.Equal(user, read);
        Assert.False(user.Active);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroupAsync_CreatedGroup_ReturnsEveryStoredField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var group = await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken);

        rig.Db.ChangeTracker.Clear();

        // Act
        var read = await rig.Store.GetGroupAsync(EfScimStoreValues.Scope, group.Id, TestCancellationToken);

        // Assert
        Assert.Equal(group, read);
    }

    [Theory]
    [DatabaseLines("user-by-group-id")]
    [DatabaseLines("group-by-user-id")]
    [DatabaseLines("other-source")]
    [DatabaseLines("other-tenant")]
    [DatabaseLines("uppercase-id")]
    public async Task GetUserOrGroupAsync_OtherTypeInventoryOrIdSpelling_ReturnsNull(
        int databaseLevel,
        int efLevel,
        string lookup
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var user = await rig.Store.CreateUserAsync(
            EfScimStoreValues.Scope,
            EfScimStoreValues.Alice,
            TestCancellationToken);

        var group = await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken);

        rig.Db.ChangeTracker.Clear();

        // Act
        var read = lookup switch
        {
            "user-by-group-id" => await rig.Store.GetUserAsync(
                EfScimStoreValues.Scope,
                group.Id,
                TestCancellationToken),
            "group-by-user-id" => await rig.Store.GetGroupAsync(
                EfScimStoreValues.Scope,
                user.Id,
                TestCancellationToken),
            "other-source" => await rig.Store.GetUserAsync(
                new ScimProvisioningScope("tenant", "other", "actor"),
                user.Id,
                TestCancellationToken),
            "other-tenant" => await rig.Store.GetUserAsync(
                new ScimProvisioningScope("other", "source", "actor"),
                user.Id,
                TestCancellationToken),
            _ => await rig.Store.GetUserAsync(
                EfScimStoreValues.Scope,
                user.Id.ToUpperInvariant(),
                TestCancellationToken),
        };

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_AfterAUser_ReservesOneIdentityForEach(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.Store.CreateUserAsync(EfScimStoreValues.Scope, EfScimStoreValues.Alice, TestCancellationToken);

        // Act
        await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken);

        // Assert
        Assert.Equal(
            2,
            await rig
                .Db
                .Set<ScimIdentityReservation>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_NewUser_JournalsItsActorRevisionTimeAndAttributes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var user = await rig.Store.CreateUserAsync(
            EfScimStoreValues.Scope,
            EfScimStoreValues.Alice,
            TestCancellationToken);

        // Assert
        var entry = await rig
            .Db
            .Set<ScimJournalEntry>()
            .SingleAsync(row => row.ResourceId == user.Id, TestCancellationToken);

        Assert.Equal(EfScimStoreValues.Scope.ActorId, entry.ActorId);
        Assert.Null(entry.PreviousRevision);
        Assert.Equal(1, entry.Revision);
        Assert.Equal(user.Created.UtcTicks, entry.ChangedUtcTicks);
        Assert.Equal("userName externalId displayName active", entry.ChangedAttributes);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_SerializationFailureWithoutACommittedReservation_Returns503WithoutTrace(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        Assert.SkipWhen(
            rig.Database.Engine == "postgres",
            "PostgreSQL repeats a creation that a serialization failure rolled back.");

        var calls = 0;
        var store = CreateStore(
            rig.Db,
            new Mapping((_, _, _, _) =>
            {
                calls++;
                return Task.CompletedTask;
            }));

        rig.Db.SavingChanges += FailSerialization;

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("Team"),
            TestCancellationToken));

        // Assert
        rig.Db.SavingChanges -= FailSerialization;
        var busy = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.Equal((503, null), (busy.Status, busy.ScimType));
        Assert.Equal(1, calls);
        Assert.False(
            await rig
                .Db
                .Set<ScimIdentityReservation>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_PersistentSerializationFailureOnPostgres_RunsTheCreateFiveTimesWithoutTrace(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        Assert.SkipUnless(rig.Database.Engine == "postgres", "Only PostgreSQL repeats a rolled back creation.");
        var calls = 0;
        var store = CreateStore(
            rig.Db,
            new Mapping((_, _, _, _) =>
            {
                calls++;
                return Task.CompletedTask;
            }));

        rig.Db.SavingChanges += FailSerialization;

        // Act
        _ = await Record.ExceptionAsync(() => store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("Team"),
            TestCancellationToken));

        // Assert
        rig.Db.SavingChanges -= FailSerialization;
        Assert.Equal(5, calls);
        Assert.False(
            await rig
                .Db
                .Set<ScimIdentityReservation>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_AfterARolledBackSerializationFailure_CreatesTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        rig.Db.SavingChanges += FailSerialization;
        _ = await Record.ExceptionAsync(() => rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("Team"),
            TestCancellationToken));

        rig.Db.SavingChanges -= FailSerialization;

        // Act
        var created = await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("Team"),
            TestCancellationToken);

        // Assert
        Assert.NotNull(created);
    }

    private static void FailSerialization(
        object? sender,
        SavingChangesEventArgs args
    ) => throw new InvalidOperationException(
        "Simulated execution strategy failure.",
        new DbUpdateException("Save failed.", new SerializationFailure()));
}
