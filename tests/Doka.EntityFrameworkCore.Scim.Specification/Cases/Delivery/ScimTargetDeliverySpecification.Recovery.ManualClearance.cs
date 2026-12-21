namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RecipientRefusesTheDeactivation_BlocksAndOpensADeactivationIncident(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);

        // Act
        var progress = await manual.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Equal(
            ScimTargetImpact.Deactivate,
            Assert.Single(manual.Notices.Items)
                .Impact);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentOutlastsTheNoticeDelays_EscalatesFiveMinutesAfterDetectionThenReminds(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);
        await manual.Worker.DispatchAsync(TestCancellationToken);

        // Act
        // WHY: Escalation and reminder are one ordered sequence; each delay needs its own worker pass.
        await manual.OutlastNoticeDelaysAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            [ScimIncidentStage.Opened, ScimIncidentStage.Escalated, ScimIncidentStage.Reminder],
            manual
                .Notices
                .Items
                .Select(note => note.Stage)
                .ToArray());

        Assert.Equal(manual.First.FirstDetected.AddMinutes(5), manual.Notices.Items[1].Scheduled);
    }

    [Theory]
    [DatabaseLines]
    public async Task RequestRecoveryAsync_AdministratorOfAnotherTenant_IsRefused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);
        await manual.ArrangeRemindedIncidentAsync(TestCancellationToken);

        // Act
        var requested = await manual.Worker.RequestRecoveryAsync(
            new ScimProvisioningScope("wrong", "idp", "admin"),
            manual.First.Affected.MessageId,
            ScimRepairMethod.Redeliver,
            TestCancellationToken);

        // Assert
        Assert.False(requested);
    }

    [Theory]
    [DatabaseLines]
    public async Task RequestRecoveryAsync_ActorWithoutRecoveryAuthority_IsRefused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);
        await manual.ArrangeRemindedIncidentAsync(TestCancellationToken);

        // Act
        var requested = await manual.Worker.RequestRecoveryAsync(
            new ScimProvisioningScope("tenant", "idp", "stranger"),
            manual.First.Affected.MessageId,
            ScimRepairMethod.Redeliver,
            TestCancellationToken);

        // Assert
        Assert.False(requested);
    }

    [Theory]
    [DatabaseLines]
    public async Task RequestRecoveryAsync_AuthorizedAdministrator_IsAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);
        await manual.ArrangeRemindedIncidentAsync(TestCancellationToken);

        // Act
        var requested = await manual.RequestRedeliveryAsync(TestCancellationToken);

        // Assert
        Assert.True(requested);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ManualRedeliveryUnderManualClearance_SupersedesTheMessageWithoutANewNotice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);
        await manual.ArrangeRemindedIncidentAsync(TestCancellationToken);
        await manual.RequestRedeliveryAsync(TestCancellationToken);

        // Act
        await manual.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(3, manual.Notices.Items.Count);
        Assert.Equal(ScimDeliveryState.Superseded, (await ReadSingleMessageAsync(rig.Db, TestCancellationToken)).State);
    }

    [Theory]
    [DatabaseLines]
    public async Task ApproveClearanceAsync_RedeliveredIncident_IsAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);
        await manual.ArrangeRedeliveredIncidentAsync(TestCancellationToken);

        // Act
        var approved = await manual.Worker.ApproveClearanceAsync(Scope, manual.First.IncidentId, TestCancellationToken);

        // Assert
        Assert.True(approved);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ClearanceApproved_ClearsTheIncidentUnderItsAnchorAndDropsThePayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var manual = await ManualClearance.StartAsync(rig, TestCancellationToken);
        await manual.ArrangeRedeliveredIncidentAsync(TestCancellationToken);
        await manual.Worker.ApproveClearanceAsync(Scope, manual.First.IncidentId, TestCancellationToken);
        rig.Sandbox.Clock.Advance(TimeSpan.FromMinutes(2));

        // Act
        await manual.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimIncidentStage.Cleared, manual.Notices.Items[^1].Stage);
        Assert.All(manual.Notices.Items, item => Assert.Equal(manual.First.IncidentId, item.IncidentId));
        Assert.Equal(
            4,
            manual
                .Notices
                .Items
                .Select(note => note.NoticeId)
                .Distinct()
                .Count());

        Assert.Null((await ReadSingleMessageAsync(rig.Db, TestCancellationToken)).Payload);
    }

    /// <summary>
    /// An inactive account the recipient refuses, delivered by a worker without automatic recovery whose incidents
    /// need a separate manual clearance.
    /// </summary>
    private sealed class ManualClearance
    {
        private ManualClearance(
            RecoveryRig rig
        )
        {
            var profile = CreateAccountProfile();
            Rig = rig;
            UserStore = rig.Sandbox.Store(rig.Db, profile);
            Worker = new EfScimDeliveryDispatcher<TestDb>(
                UserStore,
                profile,
                new EfScimFencedTarget<TargetDb>(rig.Targets, new TargetProjection { RefuseOrdinary = true }),
                rig.Sandbox.Clock,
                new ScimDeliveryOptions
                {
                    AutomaticRecovery = false,
                    ManualClearance = true,
                    RetiredPayloadRetention = TimeSpan.FromMinutes(1),
                },
                notices: Notices);
        }

        internal Notices Notices { get; } = new();

        internal EfScimDeliveryDispatcher<TestDb> Worker { get; }

        /// <summary>Gets the notice that opened the incident; every later notice carries its anchor.</summary>
        internal ScimIncidentNotice First => Notices.Items.Count > 0
            ? Notices.Items[0]
            : throw new InvalidOperationException("No incident was opened.");

        private RecoveryRig Rig { get; }

        private EfScimStore<TestDb> UserStore { get; }

        internal static async Task<ManualClearance> StartAsync(
            RecoveryRig rig,
            CancellationToken cancellationToken
        )
        {
            var manual = new ManualClearance(rig);
            await manual.UserStore.CreateUserAsync(
                Scope,
                new ScimUserCreate("alice", Active: false),
                cancellationToken);

            return manual;
        }

        /// <summary>Passes the escalation delay and then the reminder delay, with one worker pass after each.</summary>
        internal async Task OutlastNoticeDelaysAsync(
            CancellationToken cancellationToken
        )
        {
            Rig.Sandbox.Clock.Advance(TimeSpan.FromMinutes(6));
            await Worker.DispatchAsync(cancellationToken);
            Rig.Sandbox.Clock.Advance(TimeSpan.FromMinutes(45));
            await Worker.DispatchAsync(cancellationToken);
        }

        internal async Task ArrangeRemindedIncidentAsync(
            CancellationToken cancellationToken
        )
        {
            await Worker.DispatchAsync(cancellationToken);
            await OutlastNoticeDelaysAsync(cancellationToken);
        }

        internal Task<bool> RequestRedeliveryAsync(
            CancellationToken cancellationToken
        ) => Worker.RequestRecoveryAsync(
            Scope,
            First.Affected.MessageId,
            ScimRepairMethod.Redeliver,
            cancellationToken);

        internal async Task ArrangeRedeliveredIncidentAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeRemindedIncidentAsync(cancellationToken);
            await RequestRedeliveryAsync(cancellationToken);
            await Worker.DispatchAsync(cancellationToken);
        }
    }
}
