namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CreatorWithoutTheGrant_IsDeniedAndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var channel = new CreationChannel(rig);
        await using var pending = rig.Sandbox.Open();

        // Act
        var attempt = await ScimHostAdminCreation.CreateAsync(
            channel.FailingStore(pending),
            false,
            TestCancellationToken);

        // Assert
        Assert.True(attempt.Denied);
        Assert.Null(attempt.Id);
        await using var observed = rig.Sandbox.Open();
        var source = await ScimHostAdminCreation.ReadSourceAsync(observed, TestCancellationToken);
        Assert.Equal(0, source.Users);
        Assert.Empty(source.Journal);
        Assert.Empty(
            await observed
                .Set<ScimDeliveryMessage>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_HostMappingFails_ThrowsAndLeavesNeitherResourceNorIntent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var channel = new CreationChannel(rig);
        await using var pending = rig.Sandbox.Open();

        // Act
        var error = await Record.ExceptionAsync(() => ScimHostAdminCreation.CreateAsync(
            channel.FailingStore(pending),
            true,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var observed = rig.Sandbox.Open();
        var source = await ScimHostAdminCreation.ReadSourceAsync(observed, TestCancellationToken);
        Assert.Equal(0, source.Users);
        Assert.Empty(source.Journal);
        Assert.Empty(
            await observed
                .Set<ScimDeliveryMessage>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_AllowedCreatorAfterFailedAttempts_CommitsTheResourceWithOneIntentAndNoAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var channel = new CreationChannel(rig);
        await channel.ArrangeFailedAttemptsAsync(TestCancellationToken);
        await using var primary = rig.Sandbox.Open();

        // Act
        var attempt = await ScimHostAdminCreation.CreateAsync(
            rig.Sandbox.Store(primary, channel.Profile),
            true,
            TestCancellationToken);

        // Assert
        var id = Assert.IsType<string>(attempt.Id);
        var source = await ScimHostAdminCreation.ReadSourceAsync(rig.Db, TestCancellationToken);
        Assert.Equal(1, source.Users);
        Assert.Equal([ScimHostAdminCreation.CreatedEntry(id)], source.Journal);
        Assert.Single(
            await rig
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));

        Assert.Equal(0, await rig.CountAccountsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RecipientUnavailable_RetriesAndKeepsTheIntentWithItsPayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var channel = new CreationChannel(rig);
        await channel.ArrangeCreatedAsync(TestCancellationToken);
        var intent = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        await using var sender = rig.Sandbox.Open();

        // Act
        var progress = await channel
            .Dispatcher(sender, new UnavailableTarget(channel.FencedTarget))
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Retrying, progress);
        var pendingMessage = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        Assert.Equal(intent.OperationId, pendingMessage.OperationId);
        Assert.NotNull(pendingMessage.Payload);
        Assert.Equal(0, await rig.CountAccountsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RestartAfterTheRetryDelay_ConfirmsTheIntentAsOneIndependentAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var channel = new CreationChannel(rig);
        var id = await channel.ArrangeRetriedAsync(TestCancellationToken);
        await using var restarted = rig.Sandbox.Open();
        var dispatcher = channel.Dispatcher(restarted, channel.FencedTarget);

        // Act
        var progress = await dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var account = await rig.ReadAccountAsync(TestCancellationToken);
        Assert.Equal((id, 1L, true), (account.Id, account.Revision, account.EffectiveActive));
        await using var target = rig.Targets.CreateDbContext();
        Assert.Equal(
            1,
            await target
                .Set<ScimTargetFenceRow>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AfterTheConfirmation_IsIdleAndKeepsTheIntentWithoutPayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var channel = new CreationChannel(rig);
        await channel.ArrangeCreatedAsync(TestCancellationToken);
        var intent = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        await channel.ArrangeRetriedAfterCreationAsync(TestCancellationToken);
        await using var restarted = rig.Sandbox.Open();
        var dispatcher = channel.Dispatcher(restarted, channel.FencedTarget);
        await dispatcher.DispatchAsync(TestCancellationToken);

        // Act
        var progress = await dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        var confirmed = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        Assert.Equal(intent.OperationId, confirmed.OperationId);
        Assert.Null(confirmed.Payload);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_RecipientChangesTheIndependentAccount_LeavesTheSourceAndItsIntentUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var channel = new CreationChannel(rig);
        var id = await channel.ArrangeRetriedAsync(TestCancellationToken);
        await using (var restarted = rig.Sandbox.Open())
        {
            var dispatcher = channel.Dispatcher(restarted, channel.FencedTarget);
            await dispatcher.DispatchAsync(TestCancellationToken);
            await dispatcher.DispatchAsync(TestCancellationToken);
        }

        await using var target = rig.Targets.CreateDbContext();
        var account = await target
            .Accounts
            .AsTracking()
            .SingleAsync(TestCancellationToken);

        account.EffectiveActive = false;

        // Act
        await target.SaveChangesAsync(TestCancellationToken);

        // Assert
        var source = await ScimHostAdminCreation.ReadSourceAsync(rig.Db, TestCancellationToken);
        Assert.Equal(1, source.Users);
        Assert.Equal([ScimHostAdminCreation.CreatedEntry(id)], source.Journal);
        Assert.Single(
            await rig
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));
    }

    /// <summary>
    /// The host admin command, whose created account a fenced recipient receives as an independent account.
    /// </summary>
    private sealed class CreationChannel
    {
        private readonly RecoveryRig _rig;

        internal CreationChannel(
            RecoveryRig rig
        )
        {
            _rig = rig;
            FencedTarget = new EfScimFencedTarget<TargetDb>(rig.Targets, new TargetProjection());
        }

        internal ScimDeliveryProfile Profile { get; } = CreateAccountProfile();

        internal EfScimFencedTarget<TargetDb> FencedTarget { get; }

        /// <summary>Creates a store whose host mapping fails after the delivery mapping ran.</summary>
        internal EfScimStore<TestDb> FailingStore(
            TestDb db
        ) => new(
            db,
            new ScimUserNamePreparation(),
            _rig.Sandbox.Clock,
            [],
            [new ScimDeliveryMapping<TestDb>(Profile), new FailingMapping()]);

        internal EfScimDeliveryDispatcher<TestDb> Dispatcher(
            TestDb db,
            IScimTargetReceiver receiver
        ) => new(_rig.Sandbox.Store(db, Profile), Profile, receiver, _rig.Sandbox.Clock, new ScimDeliveryOptions());

        /// <summary>Runs the denied creation and the creation whose host mapping fails.</summary>
        internal async Task ArrangeFailedAttemptsAsync(
            CancellationToken cancellationToken
        )
        {
            await using var pending = _rig.Sandbox.Open();
            var failing = FailingStore(pending);
            await ScimHostAdminCreation.CreateAsync(failing, false, cancellationToken);
            _ = await Record.ExceptionAsync(() => ScimHostAdminCreation.CreateAsync(failing, true, cancellationToken));
        }

        /// <summary>Creates the account after the failed attempts and returns its id.</summary>
        internal async Task<string> ArrangeCreatedAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeFailedAttemptsAsync(cancellationToken);
            await using var primary = _rig.Sandbox.Open();
            var attempt = await ScimHostAdminCreation.CreateAsync(
                _rig.Sandbox.Store(primary, Profile),
                true,
                cancellationToken);

            return attempt.Id ?? throw new InvalidOperationException("The allowed creator created nothing.");
        }

        /// <summary>Lets an unavailable recipient retry the created account and passes the retry delay.</summary>
        internal async Task ArrangeRetriedAfterCreationAsync(
            CancellationToken cancellationToken
        )
        {
            await using (var sender = _rig.Sandbox.Open())
            {
                await Dispatcher(sender, new UnavailableTarget(FencedTarget))
                    .DispatchAsync(cancellationToken);
            }

            _rig.Sandbox.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        internal async Task<string> ArrangeRetriedAsync(
            CancellationToken cancellationToken
        )
        {
            var id = await ArrangeCreatedAsync(cancellationToken);
            await ArrangeRetriedAfterCreationAsync(cancellationToken);

            return id;
        }
    }

    private sealed class UnavailableTarget : IScimTargetReceiver
    {
        private readonly IScimTargetReceiver _actual;

        public UnavailableTarget(
            IScimTargetReceiver actual
        )
        {
            _actual = actual;
        }

        public bool CanRepeatUnknown => _actual.CanRepeatUnknown;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => _actual.IsAuthorizedAsync(operation, fields, cancellationToken);

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        ) => Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Transient));
    }
}
