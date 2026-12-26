namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RequestRecoveryAsync_RedeliveryOfARetiredMessageWithoutPayload_IsRefused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        var retired = await line.ReadMessageAsync();

        // Act
        var accepted = await worker.RequestRecoveryAsync(
            Scope,
            retired.Id,
            ScimRepairMethod.Redeliver,
            TestCancellationToken);

        // Assert
        Assert.Equal((ScimDeliveryState.Superseded, null, false), (retired.State, retired.Payload, accepted));
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_SuccessorOfABlockedMessage_ReportsTheBlockingPredecessor(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        var id = await line.ArrangeBlockedDeactivationAsync();
        await line.DeleteUserAsync(id);
        var successor = await line.ReadMessageAsync(sequence: 2);

        // Act
        var status = await line.InspectAsync(successor.Id);

        // Assert
        Assert.Equal(("Pending", true), (status.State, status.BlockedByPredecessor));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeletionBehindABlockedOrdinaryChange_OpensAnIncidentForTheDeletion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Permanent);
        var id = await line.CreateUserAsync("alice");
        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        await line.DeleteUserAsync(id);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var notice = Assert.Single(line.Notices.Items);
        Assert.Equal(
            (ScimIncidentStage.Opened, ScimTargetImpact.Retire, 2),
            (notice.Stage, notice.Impact, notice.Affected.Sequence));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_BlockedOrdinaryChange_OpensNoIncident(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Permanent);
        await line.CreateUserAsync("alice");

        // Act
        await line.DispatchRepeatedlyAsync(2);

        // Assert
        Assert.Empty(line.Notices.Items);
        Assert.Empty(line.Repairs.Requests);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairProved_LinksTheRetiredMessageToItsRecovery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var message = await line.ReadMessageAsync();
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal(ScimDeliveryState.Superseded, message.State);
        Assert.NotNull(message.EvidenceId);
        Assert.Equal((recovery.Id, recovery.Evidence), (message.RecoveryId, message.EvidenceId));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CancellationProved_LinksTheCancelledDeactivationToItsRecovery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                AutomaticRecovery = false,
                MaximumAge = TimeSpan.FromMinutes(1),
            });

        await line.CreateUserAsync("alice", active: false);
        line.Clock.Advance(TimeSpan.FromMinutes(1));
        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        await worker.RequestRecoveryAsync(
            Scope,
            (await line.ReadMessageAsync()).Id,
            ScimRepairMethod.Cancel,
            TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var message = await line.ReadMessageAsync();
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal((ScimDeliveryState.Cancelled, "maximum-age"), (message.State, message.OutcomeReason));
        Assert.NotNull(message.EvidenceId);
        Assert.Equal((recovery.Id, recovery.Evidence), (message.RecoveryId, message.EvidenceId));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ExpiredDeactivation_OpensAnIncident(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                AutomaticRecovery = false,
                MaximumAge = TimeSpan.FromMinutes(1),
            });

        await line.CreateUserAsync("alice", active: false);
        line.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var notice = Assert.Single(line.Notices.Items);
        Assert.Equal((ScimTargetImpact.Deactivate, "manual-authorization"), (notice.Impact, notice.Reason));
        Assert.Empty(line.Receiver.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AutomaticRedelivery_RepairsWithTheOriginalValues(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRepairMethod = ScimRepairMethod.Redeliver });

        await line.ArrangeBlockedDeactivationAsync();

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var input = Assert.Single(Assert.Single(line.Repairs.Inputs));
        Assert.Equal(
            JsonValueKind.False,
            input.Values.GetProperty(ScimIdentitySchemas.User.Id + ":active")
                .ValueKind);

        Assert.Equal(ScimDeliveryState.Superseded, (await line.ReadMessageAsync()).State);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SnapshotRepairOfAManagementEffect_KeepsItBlockedWithTheObstacle(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();
        var message = await line.ReadMessageAsync();
        var marker = JsonSerializer.Serialize(
            new ScimTargetResumeMarker(Guid.NewGuid(), "status", Guid.NewGuid(), 2, 1));

        await line
            .Db
            .Set<ScimDeliveryMessage>()
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ManagementMarker, marker),
                TestCancellationToken);

        var worker = line.Worker();
        await worker.RequestRecoveryAsync(Scope, message.Id, ScimRepairMethod.Reconcile, TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Empty(line.Repairs.Requests);
        Assert.Equal(
            (ScimDeliveryState.Blocked, "exact-management-effect-required"),
            ((await line.ReadMessageAsync()).State, (await line.ReadRecoveryAsync()).LastObstacle));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RedeliveryOfAnOlderMappingGeneration_KeepsItBlockedWithTheObstacle(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();
        var message = await line.ReadMessageAsync();
        line.Options = line.Options with { PolicyRevision = "2" };
        line.Profile = new ScimDeliveryProfile(
            "tenant",
            "idp",
            "app",
            "account",
            2,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "active", null)]);

        var worker = line.Worker();
        await worker.ActivatePolicyAsync(Scope, "1", (_, _, _, _) => true, 1, TestCancellationToken);
        await worker.RequestRecoveryAsync(Scope, message.Id, ScimRepairMethod.Redeliver, TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Empty(line.Repairs.Requests);
        Assert.Equal(
            (ScimDeliveryState.Blocked, "current-input-release-unavailable"),
            ((await line.ReadMessageAsync()).State, (await line.ReadRecoveryAsync()).LastObstacle));
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectStreamAsync_HistoryCleaned_ReturnsTheLastConfirmedRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var (worker, id) = await ArrangeCleanedStreamAsync(sandbox, db, TestCancellationToken);

        // Act
        var status = await worker.InspectStreamAsync(Scope, id, null, new Proof(), TestCancellationToken);

        // Assert
        Assert.Equal(
            0,
            await db
                .Set<ScimDeliveryMessage>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            new ScimTargetStreamStatus(
                new ScimTargetStreamKey("tenant", "idp", "app", "profile", "User", id),
                1,
                1,
                1,
                false,
                null),
            status);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectStreamAsync_LaterChangeWaiting_KeepsTheConfirmedRevisionBehindTheLastSequence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var (worker, id) = await ArrangeCleanedStreamAsync(sandbox, db, TestCancellationToken);
        await sandbox
            .Store(db, CreateProfile())
            .DeleteAsync(Scope, ScimIdentityResourceTypes.User, id, null, TestCancellationToken);

        // Act
        var status = await worker.InspectStreamAsync(Scope, id, null, new Proof(), TestCancellationToken);

        // Assert
        Assert.Equal(
            (2L, 1L, 1L, false),
            (status?.LastSequence, status?.ConfirmedSequence, status?.ConfirmedRevision, status?.Deleted));
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectStreamAsync_OperatorWithoutTheGrant_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var (worker, id) = await ArrangeCleanedStreamAsync(sandbox, db, TestCancellationToken);

        // Act
        var status = await worker.InspectStreamAsync(
            new ScimProvisioningScope("tenant", "idp", "stranger"),
            id,
            null,
            new Proof(),
            TestCancellationToken);

        // Assert
        Assert.Null(status);
    }

    /// <summary>Confirms the creation of a user and cleans its delivery history.</summary>
    private static async Task<(EfScimDeliveryDispatcher<TestDb> Worker, string Id)> ArrangeCleanedStreamAsync(
        Sandbox sandbox,
        TestDb db,
        CancellationToken cancellationToken
    )
    {
        var profile = CreateProfile();
        var store = sandbox.Store(db, profile);
        var user = await store.CreateUserAsync(Scope, new ScimUserCreate("alice"), cancellationToken);
        var worker = new EfScimDeliveryDispatcher<TestDb>(
            store,
            profile,
            new Receiver(),
            sandbox.Clock,
            new ScimDeliveryOptions { HistoryRetention = TimeSpan.FromDays(2) });

        await worker.DispatchAsync(cancellationToken);
        sandbox.Clock.Advance(TimeSpan.FromDays(2));
        await worker.DispatchAsync(cancellationToken);

        return (worker, user.Id);
    }
}
