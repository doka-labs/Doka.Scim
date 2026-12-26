namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TransientResult_RetriesWithinTheConfiguredBackoff(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var worker = await ArrangeTransientDeliveryAsync(
            sandbox,
            db,
            new ScimDeliveryOptions { Backoff = TimeSpan.FromSeconds(10) });

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var message = await ReadSingleMessageAsync(db, TestCancellationToken);

        // WHY: The jitter shortens a delay by at most half.
        Assert.InRange(
            TimeSpan.FromTicks(
                message.Due
                - sandbox.Clock.GetUtcNow()
                    .UtcTicks),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(10));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_LaterTransientResult_RetriesWithinTheMaximumBackoff(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var worker = await ArrangeTransientDeliveryAsync(
            sandbox,
            db,
            new ScimDeliveryOptions
            {
                Attempts = 9,
                Backoff = TimeSpan.FromSeconds(4),
                MaximumBackoff = TimeSpan.FromSeconds(5),
            });

        for (var attempt = 1; attempt < 3; attempt++)
        {
            await worker.DispatchAsync(TestCancellationToken);
            sandbox.Clock.Advance(TimeSpan.FromSeconds(5));
        }

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        // WHY: The third delay would be 16 seconds without the limit, and its jitter leaves at least 8.
        var message = await ReadSingleMessageAsync(db, TestCancellationToken);
        Assert.Equal(3, message.Attempts);
        Assert.InRange(
            TimeSpan.FromTicks(
                message.Due
                - sandbox.Clock.GetUtcNow()
                    .UtcTicks),
            TimeSpan.FromSeconds(2.5),
            TimeSpan.FromSeconds(5));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecondMappingWithinAParallelismOfTwo_DeliversBesideTheOpenClaim(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        await using var second = sandbox.Open();
        var options = new ScimDeliveryOptions { Parallelism = 2 };
        await Store(sandbox, db)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busy = new Receiver { Hold = hold };
        var open = Dispatcher(sandbox, db, CreateProfile(), busy, options)
            .DispatchAsync(TestCancellationToken);

        await busy.Started.Task.WaitAsync(TestCancellationToken);

        // Act
        ScimDeliveryProgress beside;
        try
        {
            beside = await Dispatcher(sandbox, second, CreateProfile("audit"), new Receiver(), options)
                .DispatchAsync(TestCancellationToken);
        }
        finally
        {
            hold.SetResult();
        }

        // Assert
        Assert.Equal((ScimDeliveryProgress.Confirmed, ScimDeliveryProgress.Confirmed), (beside, await open));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_BlockedMessageWithRedeliveryPreferred_PlansARedelivery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var worker = await ArrangeRefusedDeactivationAsync(
            sandbox,
            db,
            new ScimDeliveryOptions { AutomaticRepairMethod = ScimRepairMethod.Redeliver },
            new Notices());

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var recovery = await db
            .Set<ScimRecoveryRecord>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(ScimRepairMethod.Redeliver, recovery.Method);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentWithinTheInitialNoticeDelay_SendsNoNotice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var notices = new Notices();
        var worker = await ArrangeRefusedDeactivationAsync(sandbox, db, DelayedNotice(), notices);

        // Act
        await worker.DispatchAsync(TestCancellationToken);
        sandbox.Clock.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromTicks(1));
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Empty(notices.Items);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentAfterTheInitialNoticeDelay_SendsTheOpeningNotice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var notices = new Notices();
        var worker = await ArrangeRefusedDeactivationAsync(sandbox, db, DelayedNotice(), notices);
        await worker.DispatchAsync(TestCancellationToken);
        sandbox.Clock.Advance(TimeSpan.FromMinutes(2));

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            ScimIncidentStage.Opened,
            Assert.Single(notices.Items)
                .Stage);
    }

    [Theory]
    [DatabaseLines(true, 1)]
    [DatabaseLines(false, 0)]
    public async Task DispatchAsync_SecondRevocationBehindAnIncident_SendsItsOwnNoticeOnlyWhenRequested(
        int databaseLevel,
        int efLevel,
        bool notifyEach,
        int expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var notices = new Notices();
        var worker = await ArrangeRefusedDeactivationAsync(
            sandbox,
            db,
            new ScimDeliveryOptions { NotifyEachAffectedEffect = notifyEach },
            notices);

        await worker.DispatchAsync(TestCancellationToken);
        var user = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Select(row => EF.Property<string>(row, "Id"))
            .SingleAsync(TestCancellationToken);

        await sandbox
            .Store(db, CreateAccountProfile())
            .DeleteAsync(Scope, ScimIdentityResourceTypes.User, user, null, TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(expected, notices.Items.Count(item => item.Stage == ScimIncidentStage.AdditionalImpact));
    }

    private static ScimDeliveryOptions DelayedNotice() => new() { InitialNoticeDelay = TimeSpan.FromMinutes(2) };

    /// <summary>Creates a user whose receiver answers every attempt as transient.</summary>
    private static async Task<EfScimDeliveryDispatcher<TestDb>> ArrangeTransientDeliveryAsync(
        Sandbox sandbox,
        TestDb db,
        ScimDeliveryOptions options
    )
    {
        var profile = CreateProfile();
        var store = sandbox.Store(db, profile);
        await store.CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        return new EfScimDeliveryDispatcher<TestDb>(
            store,
            profile,
            new Receiver { Outcome = new ScimTargetResult(ScimTargetOutcome.Transient) },
            sandbox.Clock,
            options);
    }

    /// <summary>Creates an inactive user whose receiver refuses the message.</summary>
    private static async Task<EfScimDeliveryDispatcher<TestDb>> ArrangeRefusedDeactivationAsync(
        Sandbox sandbox,
        TestDb db,
        ScimDeliveryOptions options,
        Notices notices
    )
    {
        var profile = CreateAccountProfile();
        var store = sandbox.Store(db, profile);
        await store.CreateUserAsync(Scope, new ScimUserCreate("alice", Active: false), TestCancellationToken);

        return new EfScimDeliveryDispatcher<TestDb>(
            store,
            profile,
            new Receiver { Authorized = false },
            sandbox.Clock,
            options,
            notices: notices);
    }
}
