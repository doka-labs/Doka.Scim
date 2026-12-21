namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DispatchAsync_ActiveAccountCreated_ConfirmsTheDelivery(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken,
            tracking);

        var repair = new RecipientRepair(rig);
        await repair.CreateActiveAccountAsync(TestCancellationToken);

        // Act
        var progress = await repair.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DispatchAsync_RecipientRefusesTheDeactivation_BlocksOpensAnIncidentAndKeepsTheAccountActive(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken,
            tracking);

        var repair = new RecipientRepair(rig);
        await repair.ArrangeRefusedDeactivationAsync(TestCancellationToken);

        // Act
        var progress = await repair.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Equal(
            ScimIncidentStage.Opened,
            Assert.Single(repair.Notices.Items)
                .Stage);

        Assert.True((await rig.ReadAccountAsync(TestCancellationToken)).EffectiveActive);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DispatchAsync_RefusedDeactivationRepaired_IsIdleAndClearsTheIncident(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken,
            tracking);

        var repair = new RecipientRepair(rig);
        await repair.ArrangeRefusedDeactivationAsync(TestCancellationToken);
        await repair.Worker.DispatchAsync(TestCancellationToken);

        // Act
        var progress = await repair.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.Equal(
            [ScimIncidentStage.Opened, ScimIncidentStage.Cleared],
            repair
                .Notices
                .Items
                .Select(note => note.Stage)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DispatchAsync_RefusedDeactivationRepaired_RetiresTheMessageWithEvidenceAndWithoutPayload(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken,
            tracking);

        var repair = new RecipientRepair(rig);
        await repair.ArrangeRefusedDeactivationAsync(TestCancellationToken);
        await repair.Worker.DispatchAsync(TestCancellationToken);

        // Act
        await repair.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        var retired = await repair.ReadRetiredDeactivationAsync(TestCancellationToken);
        Assert.Equal(ScimDeliveryState.Superseded, retired.State);
        Assert.Equal("permanent", retired.OutcomeReason);
        Assert.NotNull(retired.EvidenceId);
        Assert.Null(retired.Payload);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DeliverAsync_LateOriginalEffectAfterTheRepair_IsPermanentAndKeepsTheRepairedLocalState(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken,
            tracking);

        var repair = new RecipientRepair(rig);
        await repair.ArrangeRepairedDeactivationAsync(TestCancellationToken);
        var retired = await repair.ReadRetiredDeactivationAsync(TestCancellationToken);

        // Act
        var late = await repair.DeliverLateActivationAsync(retired, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Permanent, late.Outcome);
        var verified = await rig.ReadAccountAsync(TestCancellationToken);
        Assert.False(verified.EffectiveActive);
        Assert.Equal("local-only", verified.Note);
        Assert.Equal(2, verified.Revision);
        Assert.Equal(2, await rig.ReadFenceSequenceAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DispatchAsync_ReactivationAfterTheRepair_ConfirmsAndKeepsTheLocalState(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken,
            tracking);

        var repair = new RecipientRepair(rig);
        await repair.ArrangeRepairedDeactivationAsync(TestCancellationToken);
        await repair.DeliverLateActivationAsync(
            await repair.ReadRetiredDeactivationAsync(TestCancellationToken),
            TestCancellationToken);

        await repair.ReactivateAsync(TestCancellationToken);

        // Act
        var progress = await repair.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var restored = await rig.ReadAccountAsync(TestCancellationToken);
        Assert.True(restored.EffectiveActive);
        Assert.Equal("local-only", restored.Note);
        Assert.Equal(3, restored.Revision);
        Assert.Equal(3, await rig.ReadFenceSequenceAsync(TestCancellationToken));
    }

    /// <summary>
    /// An active account delivered into a recipient database that later refuses the deactivation, so the worker
    /// repairs it and a late copy of the original effect must stay fenced.
    /// </summary>
    private sealed class RecipientRepair
    {
        private readonly TargetProjection _effects = new();
        private readonly ScimDeliveryProfile _profile = CreateAccountProfile();
        private readonly RecoveryRig _rig;
        private readonly EfScimStore<TestDb> _store;
        private string? _aliceId;

        internal RecipientRepair(
            RecoveryRig rig
        )
        {
            _rig = rig;
            Fenced = new EfScimFencedTarget<TargetDb>(rig.Targets, _effects);
            _store = rig.Sandbox.Store(rig.Db, _profile);
            Worker = new EfScimDeliveryDispatcher<TestDb>(
                _store,
                _profile,
                Fenced,
                rig.Sandbox.Clock,
                new ScimDeliveryOptions(),
                notices: Notices);
        }

        private EfScimFencedTarget<TargetDb> Fenced { get; }

        internal Notices Notices { get; } = new();

        internal EfScimDeliveryDispatcher<TestDb> Worker { get; }

        private string AliceId => _aliceId ?? throw new InvalidOperationException("The account was not created.");

        internal async Task CreateActiveAccountAsync(
            CancellationToken cancellationToken
        )
        {
            var alice = await _store.CreateUserAsync(
                Scope,
                new ScimUserCreate("alice", Active: true),
                cancellationToken);

            _aliceId = alice.Id;
        }

        /// <summary>
        /// Delivers the active account, then deactivates it while the recipient refuses ordinary effects.
        /// </summary>
        internal async Task ArrangeRefusedDeactivationAsync(
            CancellationToken cancellationToken
        )
        {
            await CreateActiveAccountAsync(cancellationToken);
            await Worker.DispatchAsync(cancellationToken);
            await ReplaceActiveAsync(false, cancellationToken);
            _effects.RefuseOrdinary = true;
        }

        /// <summary>Blocks the refused deactivation and lets the worker repair it.</summary>
        internal async Task ArrangeRepairedDeactivationAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeRefusedDeactivationAsync(cancellationToken);
            await Worker.DispatchAsync(cancellationToken);
            await Worker.DispatchAsync(cancellationToken);
        }

        internal Task<ScimDeliveryMessage> ReadRetiredDeactivationAsync(
            CancellationToken cancellationToken
        ) => _rig
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(job => job.Sequence == 2, cancellationToken);

        internal Task<ScimTargetResult> DeliverLateActivationAsync(
            ScimDeliveryMessage retired,
            CancellationToken cancellationToken
        ) => Fenced.DeliverAsync(
            retired.Operation(),
            JsonSerializer.SerializeToElement(
                new Dictionary<string, bool> { [ScimIdentitySchemas.User.Id + ":active"] = true }),
            cancellationToken);

        /// <summary>Lets the recipient accept ordinary effects again and reactivates the account.</summary>
        internal Task ReactivateAsync(
            CancellationToken cancellationToken
        )
        {
            _effects.RefuseOrdinary = false;
            return ReplaceActiveAsync(true, cancellationToken);
        }

        private async Task ReplaceActiveAsync(
            bool active,
            CancellationToken cancellationToken
        )
        {
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { _profile.Type.BaseSchema.Id },
                        userName = "alice",
                        active,
                    }),
                _profile.Type);

            await _store.ReplaceAsync(Scope, _profile.Type, AliceId, input, null, cancellationToken);
        }
    }
}
