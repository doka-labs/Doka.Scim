namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_AcceptedResumeIntent_AwaitsTheProjection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var resumption = await Resumption.StartAsync(rig, TestCancellationToken);

        // Act
        var progress = await resumption.AdvanceAsync(Scope, TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.AwaitingProjection, progress.State);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ProjectionStagedButNotDelivered_StillAwaitsTheProjection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var resumption = await Resumption.StartAsync(rig, TestCancellationToken);
        await resumption.AdvanceAsync(Scope, TestCancellationToken);

        // Act
        var progress = await resumption.AdvanceAsync(Scope, TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.AwaitingProjection, progress.State);
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_ProjectionNotYetDelivered_ReportsTheUnfencedEarlierDelivery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var resumption = await Resumption.StartAsync(rig, TestCancellationToken);
        await resumption.ArrangeStagedProjectionAsync(TestCancellationToken);

        // Act
        var preview = await resumption.Coordinator.PreviewAsync(Scope, resumption.Target, TestCancellationToken);

        // Assert
        Assert.Contains("earlier-delivery-unfenced", preview.Blockers);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_StagedResumeProjection_ConfirmsAndActivatesTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var resumption = await Resumption.StartAsync(rig, TestCancellationToken);
        await resumption.ArrangeStagedProjectionAsync(TestCancellationToken);

        // Act
        var progress = await resumption.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.True((await rig.ReadAccountAsync(TestCancellationToken)).EffectiveActive);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_RecipientReceiptOfAnotherOperation_StillAwaitsTheProjection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var resumption = await Resumption.StartAsync(rig, TestCancellationToken);
        await resumption.ArrangeStagedProjectionAsync(TestCancellationToken);
        await resumption.Worker.DispatchAsync(TestCancellationToken);
        await resumption.ForgeReceiptAsync(TestCancellationToken);

        // Act
        var progress = await resumption.AdvanceAsync(Scope, TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.AwaitingProjection, progress.State);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ExactRecipientReceipt_ConfirmsWithEvidenceAcrossBothDatabaseCommits(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var resumption = await Resumption.StartAsync(rig, TestCancellationToken);
        await resumption.ArrangeRestoredReceiptAsync(TestCancellationToken);

        // Act
        var done = await resumption.AdvanceAsync(Scope, TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, done.State);
        Assert.NotNull(done.Receipt?.Evidence);
        Assert.Equal(
            2,
            await rig
                .Db
                .Set<ScimDeliveryMessage>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            2,
            (await rig
                .Db
                .Decisions
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ScopeOfAnotherSource_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var resumption = await Resumption.StartAsync(rig, TestCancellationToken);
        await resumption.ArrangeRestoredReceiptAsync(TestCancellationToken);
        await resumption.AdvanceAsync(Scope, TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => resumption.AdvanceAsync(
            new ScimProvisioningScope("tenant", "other", "actor"),
            TestCancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    /// <summary>
    /// An inactive account delivered into a fenced recipient and a management resumption that reactivates it through
    /// a staged projection; the resumption confirms only on the exact recipient receipt.
    /// </summary>
    private sealed class Resumption
    {
        private readonly Guid _operation = Guid.NewGuid();
        private readonly RecoveryRig _rig;
        private string? _receipt;

        private Resumption(
            RecoveryRig rig,
            EfScimDeliveryDispatcher<TestDb> worker,
            EfScimManagementRecovery<TestDb> coordinator,
            ScimResumeTarget target
        )
        {
            _rig = rig;
            Worker = worker;
            Coordinator = coordinator;
            Target = target;
        }

        internal EfScimDeliveryDispatcher<TestDb> Worker { get; }

        internal EfScimManagementRecovery<TestDb> Coordinator { get; }

        internal ScimResumeTarget Target { get; }

        /// <summary>Delivers the inactive account, records its decision and accepts the resume intent.</summary>
        internal static async Task<Resumption> StartAsync(
            RecoveryRig rig,
            CancellationToken cancellationToken
        )
        {
            var effects = new TargetProjection();
            var fenced = new EfScimFencedTarget<TargetDb>(rig.Targets, effects);
            var profile = CreateAccountProfile();
            var store = rig.Sandbox.Store(rig.Db, profile);
            var worker = new EfScimDeliveryDispatcher<TestDb>(
                store,
                profile,
                fenced,
                rig.Sandbox.Clock,
                new ScimDeliveryOptions());

            var alice = await store.CreateUserAsync(
                Scope,
                new ScimUserCreate("alice", Active: false),
                cancellationToken);

            await worker.DispatchAsync(cancellationToken);
            var target = new ScimResumeTarget(
                "accounts",
                "app",
                alice.Id,
                effects.Incarnation.ToString(),
                "status",
                1,
                1,
                "v1");

            rig.Db.Add(
                new ResumeDecision
                {
                    Id = alice.Id,
                    Revision = 1,
                });

            await rig.Db.SaveChangesAsync(cancellationToken);
            var area = new ScimExternalResumeArea<TestDb, TargetDb>(
                "accounts",
                profile,
                ["status"],
                new ResumeSource(),
                fenced,
                rig.Sandbox.Clock);

            var coordinator = new EfScimManagementRecovery<TestDb>(store, [area], rig.Sandbox.Clock);
            var resumption = new Resumption(rig, worker, coordinator, target);
            await coordinator.AcceptAsync(
                Scope,
                new ScimResumeIntent(resumption._operation, "host-request", [target]),
                cancellationToken);

            return resumption;
        }

        internal Task<ScimResumeProgress> AdvanceAsync(
            ScimProvisioningScope scope,
            CancellationToken cancellationToken
        ) => Coordinator.AdvanceAsync(scope, _operation, Target, cancellationToken);

        /// <summary>Advances twice, so the projection is staged but not yet delivered.</summary>
        internal async Task ArrangeStagedProjectionAsync(
            CancellationToken cancellationToken
        )
        {
            await AdvanceAsync(Scope, cancellationToken);
            await AdvanceAsync(Scope, cancellationToken);
        }

        /// <summary>Replaces the operation of the recipient receipt and keeps the original for the restore.</summary>
        internal async Task ForgeReceiptAsync(
            CancellationToken cancellationToken
        )
        {
            await using var recipient = _rig.Targets.CreateDbContext();
            var account = await recipient
                .Accounts
                .AsTracking()
                .SingleAsync(cancellationToken);

            _receipt = account.Marker ?? throw new InvalidOperationException("The recipient holds no receipt.");

            var marker = JsonSerializer.Deserialize<ScimTargetResumeMarker>(_receipt)
                ?? throw new InvalidOperationException("The recipient receipt is empty.");

            account.Marker = JsonSerializer.Serialize(marker with { OperationId = Guid.NewGuid() });
            await recipient.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// Delivers the staged projection, advances once against a forged receipt and restores the exact receipt.
        /// </summary>
        internal async Task ArrangeRestoredReceiptAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeStagedProjectionAsync(cancellationToken);
            await Worker.DispatchAsync(cancellationToken);
            await ForgeReceiptAsync(cancellationToken);
            await AdvanceAsync(Scope, cancellationToken);
            await using var recipient = _rig.Targets.CreateDbContext();
            var account = await recipient
                .Accounts
                .AsTracking()
                .SingleAsync(cancellationToken);

            account.Marker = _receipt;
            await recipient.SaveChangesAsync(cancellationToken);
        }
    }
}
