namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ActivatePolicyAsync_GrantDenied_ReturnsFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var active = await ArrangeChangedPolicyWorkerAsync(sandbox, db, TestCancellationToken);

        // Act
        var activated = await active.ActivatePolicyAsync(
            Scope,
            "1",
            (_, _, _, _) => false,
            null,
            TestCancellationToken);

        // Assert
        Assert.False(activated);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivatePolicyAsync_ObsoleteResourceRevision_ReturnsFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var active = await ArrangeChangedPolicyWorkerAsync(sandbox, db, TestCancellationToken);

        // Act
        var activated = await active.ActivatePolicyAsync(
            Scope,
            "obsolete",
            (_, _, _, _) => true,
            null,
            TestCancellationToken);

        // Assert
        Assert.False(activated);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivatePolicyAsync_CurrentRevisionAndGrant_ReturnsTrue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var active = await ArrangeChangedPolicyWorkerAsync(sandbox, db, TestCancellationToken);

        // Act
        var activated = await active.ActivatePolicyAsync(Scope, "1", GrantProfile, null, TestCancellationToken);

        // Assert
        Assert.True(activated);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AfterPolicyChange_OnlyTheWorkerOfTheNewPolicyClaims(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var profile = CreateProfile();
        var receiver = new Receiver();
        var old = sandbox.Dispatch(db, profile, receiver);
        var before = await old.DispatchAsync(TestCancellationToken);
        var active = CreatePolicyWorker(sandbox, db, receiver);
        await active.ActivatePolicyAsync(Scope, "1", GrantProfile, null, TestCancellationToken);
        await sandbox
            .Store(db, profile)
            .CreateUserAsync(Scope, new ScimUserCreate("policy-test"), TestCancellationToken);

        // Act
        var stale = await old.DispatchAsync(TestCancellationToken);
        var callsAfterStale = receiver.Calls.Count;
        var current = await active.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, before);
        Assert.Equal(ScimDeliveryProgress.Idle, stale);
        Assert.Equal(0, callsAfterStale);
        Assert.Equal(ScimDeliveryProgress.Confirmed, current);
        Assert.Single(receiver.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_DifferentAdministrativeAuthority_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var uncertain = await ArrangeUncertainDeliveryAsync(sandbox, db, TestCancellationToken);

        // Act
        var status = await uncertain.Worker.InspectAsync(
            new ScimProvisioningScope("different", "idp", "auditor"),
            uncertain.MessageId,
            new Proof(),
            TestCancellationToken);

        // Assert
        Assert.Null(status);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_UnknownReceiverOutcome_ReportsUncertainOutcomeWithAvailablePayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var uncertain = await ArrangeUncertainDeliveryAsync(sandbox, db, TestCancellationToken);

        // Act
        var status = await uncertain.Worker.InspectAsync(
            Scope,
            uncertain.MessageId,
            new Proof(),
            TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, uncertain.Progress);
        Assert.NotNull(status);
        Assert.True(status.OutcomeUncertain);
        Assert.True(status.PayloadAvailable);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAppliedAsync_InexactTargetProof_ReturnsFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var uncertain = await ArrangeUncertainDeliveryAsync(sandbox, db, TestCancellationToken);

        // Act
        var reconciled = await uncertain.Worker.ReconcileAppliedAsync(
            Scope,
            uncertain.MessageId,
            new Proof(),
            TestCancellationToken);

        // Assert
        Assert.False(reconciled);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAppliedAsync_ExactTargetProof_ConfirmsWithoutPayloadOrUncertainty(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var uncertain = await ArrangeUncertainDeliveryAsync(sandbox, db, TestCancellationToken);
        var proof = new Proof { Valid = true };

        // Act
        var reconciled = await uncertain.Worker.ReconcileAppliedAsync(
            Scope,
            uncertain.MessageId,
            proof,
            TestCancellationToken);

        // Assert
        Assert.True(reconciled);
        var confirmed = await uncertain.Worker.InspectAsync(Scope, uncertain.MessageId, proof, TestCancellationToken);
        Assert.NotNull(confirmed);
        Assert.Equal("Confirmed", confirmed.State);
        Assert.False(confirmed.PayloadAvailable);
        Assert.False(confirmed.OutcomeUncertain);
        Assert.Single(uncertain.Receiver.Calls);
    }

    // WHY: Dispatching across the payload retention, the history retention and a later delete is one sequence; the
    // contract is that cleanup drops payload and history in turn while the next message keeps the next sequence.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_HistoricalCleanup_RetainsOrderAndResourceRevisionWatermark(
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
        var receiver = new Receiver();
        var worker = new EfScimDeliveryDispatcher<TestDb>(
            store,
            profile,
            receiver,
            sandbox.Clock,
            new ScimDeliveryOptions
            {
                PayloadRetention = TimeSpan.FromDays(1),
                HistoryRetention = TimeSpan.FromDays(2),
            });

        // Act
        var delivered = await worker.DispatchAsync(TestCancellationToken);
        var retainedPayload = await SingleMessagePayloadAsync(db, TestCancellationToken);
        sandbox.Clock.Advance(TimeSpan.FromDays(1));
        var afterPayloadRetention = await worker.DispatchAsync(TestCancellationToken);
        var droppedPayload = await SingleMessagePayloadAsync(db, TestCancellationToken);
        sandbox.Clock.Advance(TimeSpan.FromDays(1));
        var afterHistoryRetention = await worker.DispatchAsync(TestCancellationToken);
        var remainingMessages = await db
            .Set<ScimDeliveryMessage>()
            .CountAsync(TestCancellationToken);

        await store.DeleteAsync(Scope, ScimIdentityResourceTypes.User, alice.Id, null, TestCancellationToken);
        var deleted = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, delivered);
        Assert.NotNull(retainedPayload);
        Assert.Equal(ScimDeliveryProgress.Idle, afterPayloadRetention);
        Assert.Null(droppedPayload);
        Assert.Equal(ScimDeliveryProgress.Idle, afterHistoryRetention);
        Assert.Equal(0, remainingMessages);
        Assert.Equal(ScimDeliveryProgress.Confirmed, deleted);
        Assert.Equal(
            [1L, 2L],
            receiver
                .Calls
                .Select(operation => operation.Sequence)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeliveryAndCleanup_LeavesRevisionAndJournalUnchanged(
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
        await store.CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);
        var worker = new EfScimDeliveryDispatcher<TestDb>(
            store,
            profile,
            new Receiver(),
            sandbox.Clock,
            new ScimDeliveryOptions
            {
                PayloadRetention = TimeSpan.FromDays(1),
                HistoryRetention = TimeSpan.FromDays(2),
            });

        var before = await ResourceHistoryAsync(db, TestCancellationToken);

        // Act
        var delivered = await worker.DispatchAsync(TestCancellationToken);
        sandbox.Clock.Advance(TimeSpan.FromDays(3));
        await worker.DispatchAsync(TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, delivered);
        Assert.False(
            await db
                .Set<ScimDeliveryMessage>()
                .AnyAsync(TestCancellationToken));

        Assert.Equal(before, await ResourceHistoryAsync(db, TestCancellationToken));
    }

    /// <summary>Every stored value of the resource rows and of the journal.</summary>
    private static async Task<string[]> ResourceHistoryAsync(
        TestDb db,
        CancellationToken cancellationToken
    )
    {
        db.ChangeTracker.Clear();
        var resources = await db
            .Set<ScimResourceRecord>()
            .ToArrayAsync(cancellationToken);

        var journal = await db
            .Set<ScimJournalEntry>()
            .ToArrayAsync(cancellationToken);

        var values = resources
            .Concat<object>(journal)
            .SelectMany(row => db.Entry(row)
                .Properties)
            .Select(property => property.Metadata.Name + "=" + JsonSerializer.Serialize(property.CurrentValue))
            .ToArray();

        db.ChangeTracker.Clear();

        return values;
    }

    private static bool GrantProfile(
        ScimProvisioningScope administrator,
        string target,
        string mapping,
        string kind
    ) => target == "app" && mapping == "profile" && kind == "User";

    private static async Task<EfScimDeliveryDispatcher<TestDb>> ArrangeChangedPolicyWorkerAsync(
        Sandbox sandbox,
        TestDb db,
        CancellationToken cancellationToken
    )
    {
        var receiver = new Receiver();
        await sandbox
            .Dispatch(db, CreateProfile(), receiver)
            .DispatchAsync(cancellationToken);

        return CreatePolicyWorker(sandbox, db, receiver);
    }

    private static EfScimDeliveryDispatcher<TestDb> CreatePolicyWorker(
        Sandbox sandbox,
        TestDb db,
        Receiver receiver
    )
    {
        var profile = CreateProfile();

        return new EfScimDeliveryDispatcher<TestDb>(
            sandbox.Store(db, profile),
            profile,
            receiver,
            sandbox.Clock,
            new ScimDeliveryOptions { PolicyRevision = "new" });
    }

    private static async Task<string?> SingleMessagePayloadAsync(
        TestDb db,
        CancellationToken cancellationToken
    ) => (await db
        .Set<ScimDeliveryMessage>()
        .AsNoTracking()
        .SingleAsync(cancellationToken)).Payload;

    private static async Task<UncertainDelivery> ArrangeUncertainDeliveryAsync(
        Sandbox sandbox,
        TestDb db,
        CancellationToken cancellationToken
    )
    {
        var profile = CreateProfile();
        await sandbox
            .Store(db, profile)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), cancellationToken);

        var receiver = new Receiver
        {
            Safe = false,
            Outcome = new ScimTargetResult(ScimTargetOutcome.Unknown),
        };

        var worker = sandbox.Dispatch(db, profile, receiver);
        var progress = await worker.DispatchAsync(cancellationToken);
        var target = receiver.Calls.Single();

        return new UncertainDelivery(worker, receiver, progress, target.MessageId);
    }

    private sealed record UncertainDelivery(
        EfScimDeliveryDispatcher<TestDb> Worker,
        Receiver Receiver,
        ScimDeliveryProgress Progress,
        string MessageId
    );
}
