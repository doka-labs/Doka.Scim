namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    /// <summary>Blocks a message after two minutes and keeps retired history for five minutes.</summary>
    private static ScimDeliveryOptions Expiry() => new()
    {
        AutomaticRecovery = false,
        MaximumAge = TimeSpan.FromMinutes(2),
        RetiredHistoryRetention = TimeSpan.FromMinutes(5),
    };

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MessageOfAnotherCollection_BlocksForTheMissingEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeForeignCollectionAsync(rig, TestCancellationToken);

        // Act
        var progress = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Equal(
            "collection-evidence-unavailable",
            (await ReadSingleMessageAsync(rig.Db, TestCancellationToken)).OutcomeReason);
    }

    [Theory]
    [DatabaseLines]
    public async Task RequestRecoveryAsync_MessageBlockedForMissingEvidence_AcceptsTheRedelivery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeForeignCollectionAsync(rig, TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);
        var job = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);

        // Act
        var requested = await worker.RequestRecoveryAsync(
            Scope,
            job.Id,
            ScimRepairMethod.Redeliver,
            TestCancellationToken);

        // Assert
        Assert.True(requested);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RedeliveryWithoutCollectionEvidence_RecordsTheObstacleAndAppliesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeForeignCollectionAsync(rig, TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);
        var job = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        await worker.RequestRecoveryAsync(Scope, job.Id, ScimRepairMethod.Redeliver, TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            "collection-evidence-unavailable",
            (await rig
                .Db
                .Set<ScimRecoveryRecord>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).LastObstacle);

        await using var target = rig.Targets.CreateDbContext();
        Assert.Empty(await target.Accounts.ToListAsync(TestCancellationToken));
        Assert.Empty(
            await target
                .Set<ScimTargetFenceRow>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MessageOlderThanTheMaximumAge_BlocksAndKeepsThePayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeExpiredMessageAsync(rig, TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var expired = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        Assert.Equal(ScimDeliveryState.Blocked, expired.State);
        Assert.NotNull(expired.Payload);
    }

    [Theory]
    [DatabaseLines]
    public async Task RequestRecoveryAsync_CancelOfTheExpiredMessage_IsAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeExpiredMessageAsync(rig, TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);
        var expired = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);

        // Act
        var requested = await worker.RequestRecoveryAsync(
            Scope,
            expired.Id,
            ScimRepairMethod.Cancel,
            TestCancellationToken);

        // Assert
        Assert.True(requested);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CancelledExpiredMessage_CancelsForMaximumAgeWithoutClaimingAnAppliedRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeCancelledExpiredMessageAsync(rig, TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var cancelled = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        Assert.Equal(ScimDeliveryState.Cancelled, cancelled.State);
        Assert.Equal("maximum-age", cancelled.OutcomeReason);
        var watermark = await rig
            .Db
            .Set<ScimDeliveryStreamRecord>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(0, watermark.ConfirmedRevision);
        Assert.True(watermark.Tombstoned);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RetiredHistoryRetentionPassed_DeletesTheMessageAndKeepsTheWatermark(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeCancelledExpiredMessageAsync(rig, TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);
        rig.Sandbox.Clock.Advance(TimeSpan.FromMinutes(5));

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            0,
            await rig
                .Db
                .Set<ScimDeliveryMessage>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimDeliveryStreamRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(0, await rig.CountAccountsAsync(TestCancellationToken));
    }

    /// <summary>
    /// Creates an inactive user whose delivery message names another collection than the delivery profile.
    /// </summary>
    private static async Task<EfScimDeliveryDispatcher<TestDb>> ArrangeForeignCollectionAsync(
        RecoveryRig rig,
        CancellationToken cancellationToken
    )
    {
        var profile = CreateAccountProfile();
        var store = rig.Sandbox.Store(rig.Db, profile);
        var worker = new EfScimDeliveryDispatcher<TestDb>(
            store,
            profile,
            new EfScimFencedTarget<TargetDb>(rig.Targets, new TargetProjection()),
            rig.Sandbox.Clock,
            new ScimDeliveryOptions());

        await store.CreateUserAsync(Scope, new ScimUserCreate("alice", Active: false), cancellationToken);
        var foreign = ScimDeliveryRoute.CollectionKeyFor("User", "/Employees", ScimIdentitySchemas.User.Id);
        await rig
            .Db
            .Set<ScimDeliveryMessage>()
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.CollectionKey, foreign), cancellationToken);

        return worker;
    }

    /// <summary>Creates a user and lets its message grow older than the two-minute maximum age.</summary>
    private static async Task<EfScimDeliveryDispatcher<TestDb>> ArrangeExpiredMessageAsync(
        RecoveryRig rig,
        CancellationToken cancellationToken
    )
    {
        var worker = rig.Dispatcher(rig.Db, Expiry());
        await rig
            .Sandbox
            .Store(rig.Db, CreateProfile())
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), cancellationToken);

        rig.Sandbox.Clock.Advance(TimeSpan.FromMinutes(3));

        return worker;
    }

    /// <summary>Blocks the expired message and requests its cancellation.</summary>
    private static async Task<EfScimDeliveryDispatcher<TestDb>> ArrangeCancelledExpiredMessageAsync(
        RecoveryRig rig,
        CancellationToken cancellationToken
    )
    {
        var worker = await ArrangeExpiredMessageAsync(rig, cancellationToken);
        await worker.DispatchAsync(cancellationToken);
        var expired = await ReadSingleMessageAsync(rig.Db, cancellationToken);
        await worker.RequestRecoveryAsync(Scope, expired.Id, ScimRepairMethod.Cancel, cancellationToken);

        return worker;
    }
}
