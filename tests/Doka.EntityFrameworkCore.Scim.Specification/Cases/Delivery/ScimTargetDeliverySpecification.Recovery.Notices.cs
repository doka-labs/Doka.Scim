namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentSinkDoesNotConfirmTheNotice_BlocksAfterOfferingTheOpeningNotice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var retry = await NoticeRetry.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);

        // Act
        var progress = await retry.Original.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Single(retry.Refusing.Items);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RestartAfterAnUnconfirmedNotice_RepeatsTheSameNoticeThenEscalates(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var retry = await NoticeRetry.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await retry.Original.DispatchAsync(TestCancellationToken);
        var unconfirmed = retry.Refusing.Items.Single();
        var resumed = retry.Restart();

        // Act
        // WHY: The repeated notice and the escalation are one ordered sequence over two passes of the restarted worker.
        await resumed.DispatchAsync(TestCancellationToken);
        await resumed.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(unconfirmed, retry.Accepting.Items[0]);
        Assert.Equal(
            [ScimIncidentStage.Opened, ScimIncidentStage.Escalated],
            retry
                .Accepting
                .Items
                .Select(item => item.Stage)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task ApproveClearanceAsync_IncidentWithoutRecipientProof_IsRefused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var retry = await NoticeRetry.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await retry.Original.DispatchAsync(TestCancellationToken);
        var unconfirmed = retry.Refusing.Items.Single();
        var resumed = retry.Restart();
        await resumed.DispatchAsync(TestCancellationToken);
        await resumed.DispatchAsync(TestCancellationToken);

        // Act
        var approved = await resumed.ApproveClearanceAsync(Scope, unconfirmed.IncidentId, TestCancellationToken);

        // Assert
        Assert.False(approved);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RecipientRefusesTheParent_BlocksTheParent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var dependents = await SensitiveDependent.StartAsync(rig, TestCancellationToken);

        // Act
        var progress = await dependents.Parent.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecuritySensitiveDependentOfABlockedParent_OpensAnIncidentWithoutRepairOrEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var dependents = await SensitiveDependent.StartAsync(rig, TestCancellationToken);
        await dependents.ArrangeBlockedParentWithDependentAsync(TestCancellationToken);

        // Act
        await dependents.Child.DispatchAsync(TestCancellationToken);

        // Assert
        var firstNotice = Assert.Single(dependents.Notices.Items);
        Assert.Equal(ScimIncidentStage.Opened, firstNotice.Stage);
        var childRepair = await rig
            .Db
            .Set<ScimRecoveryRecord>()
            .AsNoTracking()
            .SingleAsync(record => record.IncidentId == firstNotice.IncidentId, TestCancellationToken);

        Assert.Equal(0, childRepair.Attempts);
        Assert.Equal(0, await rig.CountAccountsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_BlockedParentRecoveredAutomatically_AppliesOnlyTheParent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var dependents = await SensitiveDependent.StartAsync(rig, TestCancellationToken);
        await dependents.ArrangeBlockedParentWithDependentAsync(TestCancellationToken);
        await dependents.Child.DispatchAsync(TestCancellationToken);

        // Act
        await dependents.Parent.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(1, await rig.CountAccountsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DependentAfterItsParentWasRecovered_AppliesItAndClearsTheIncident(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var dependents = await SensitiveDependent.StartAsync(rig, TestCancellationToken);
        await dependents.ArrangeBlockedParentWithDependentAsync(TestCancellationToken);
        await dependents.Child.DispatchAsync(TestCancellationToken);
        await dependents.Parent.DispatchAsync(TestCancellationToken);

        // Act
        await dependents.Child.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(2, await rig.CountAccountsAsync(TestCancellationToken));
        Assert.Equal(ScimIncidentStage.Cleared, dependents.Notices.Items[^1].Stage);
    }

    /// <summary>
    /// An inactive user whose receiver refuses it, dispatched first through an incident sink that never confirms and
    /// then, after a restart six minutes later, through one that confirms.
    /// </summary>
    private sealed class NoticeRetry : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly TestDb _db;
        private readonly ScimDeliveryOptions _options = new() { AutomaticRecovery = false };
        private readonly ScimDeliveryProfile _profile = CreateAccountProfile();
        private readonly Receiver _receiver = new() { Authorized = false };
        private readonly Sandbox _sandbox;
        private readonly EfScimStore<TestDb> _writer;
        private TestDb? _reopened;

        private NoticeRetry(
            ScimTestDatabase database
        )
        {
            _database = database;
            _sandbox = new Sandbox(database);
            _db = _sandbox.Open();
            _writer = _sandbox.Store(_db, _profile);
            Original = new EfScimDeliveryDispatcher<TestDb>(
                _writer,
                _profile,
                _receiver,
                _sandbox.Clock,
                _options,
                notices: Refusing);
        }

        internal Notices Refusing { get; } = new() { Accept = false };

        internal Notices Accepting { get; } = new();

        internal EfScimDeliveryDispatcher<TestDb> Original { get; }

        public async ValueTask DisposeAsync()
        {
            if (_reopened is not null)
            {
                await _reopened.DisposeAsync();
            }

            await _db.DisposeAsync();
            _sandbox.Dispose();
            await _database.DisposeAsync();
        }

        internal static async Task<NoticeRetry> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken
        )
        {
            var retry = new NoticeRetry(await server.CreateAsync(databaseLevel, efLevel, cancellationToken));
            await retry._writer.CreateUserAsync(Scope, new ScimUserCreate("alice", Active: false), cancellationToken);

            return retry;
        }

        /// <summary>Lets six minutes pass and starts a new worker on a new context with the confirming sink.</summary>
        internal EfScimDeliveryDispatcher<TestDb> Restart()
        {
            _sandbox.Clock.Advance(TimeSpan.FromMinutes(6));
            _reopened = _sandbox.Open();

            return new EfScimDeliveryDispatcher<TestDb>(
                _sandbox.Store(_reopened, _profile),
                _profile,
                _receiver,
                _sandbox.Clock,
                _options,
                notices: Accepting);
        }
    }

    /// <summary>
    /// A parent user the recipient refuses and a group whose delivery depends on it and would revoke access, each
    /// dispatched by its own worker.
    /// </summary>
    private sealed class SensitiveDependent
    {
        private readonly EfScimStore<TestDb> _childStore;

        private SensitiveDependent(
            RecoveryRig rig,
            EfScimFencedTarget<TargetDb> sink,
            EfScimDeliveryDispatcher<TestDb> parent,
            string parentId
        )
        {
            Parent = parent;
            var child = new ScimDeliveryProfile(
                "tenant",
                "idp",
                "app",
                "groups",
                1,
                ScimIdentityResourceTypes.Group,
                [new ScimFilterPath(null, "displayName", null)],
                (_, _) => [new ScimTargetDependency("profile", "User", parentId)],
                (_, _, _) => ScimTargetImpact.Revoke);

            _childStore = rig.Sandbox.Store(rig.Db, child);
            Child = new EfScimDeliveryDispatcher<TestDb>(
                _childStore,
                child,
                sink,
                rig.Sandbox.Clock,
                new ScimDeliveryOptions(),
                notices: Notices);
        }

        internal EfScimDeliveryDispatcher<TestDb> Parent { get; }

        internal EfScimDeliveryDispatcher<TestDb> Child { get; }

        internal Notices Notices { get; } = new();

        internal static async Task<SensitiveDependent> StartAsync(
            RecoveryRig rig,
            CancellationToken cancellationToken
        )
        {
            var sink = new EfScimFencedTarget<TargetDb>(rig.Targets, new TargetProjection { RefuseOrdinary = true });
            var profile = CreateProfile();
            var parentStore = rig.Sandbox.Store(rig.Db, profile);
            var parent = new EfScimDeliveryDispatcher<TestDb>(
                parentStore,
                profile,
                sink,
                rig.Sandbox.Clock,
                new ScimDeliveryOptions());

            var alice = await parentStore.CreateUserAsync(Scope, new ScimUserCreate("alice"), cancellationToken);

            return new SensitiveDependent(rig, sink, parent, alice.Id);
        }

        /// <summary>Blocks the parent and creates the group whose delivery depends on it.</summary>
        internal async Task ArrangeBlockedParentWithDependentAsync(
            CancellationToken cancellationToken
        )
        {
            await Parent.DispatchAsync(cancellationToken);
            await _childStore.CreateGroupAsync(Scope, new ScimGroupCreate("audit"), cancellationToken);
        }
    }
}
