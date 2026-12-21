using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task CreateUserAsync_ActiveUserOfASecondSource_MakesTheSharedAccountEffective(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        db.ChangeTracker.QueryTrackingBehavior = tracking;
        await using var durable = DurableProjection.Start(
            db,
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] });

        await durable.Store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: false), TestCancellationToken);

        // Act
        await durable.Store.CreateUserAsync(Csv, new ScimUserCreate("one", Active: true), TestCancellationToken);

        // Assert
        Assert.True((await db.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DispatchAsync_FirstAccountEffect_DeliversItAsSequenceOneWithoutContributions(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        db.ChangeTracker.QueryTrackingBehavior = tracking;
        await using var durable = DurableProjection.Start(
            db,
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] });

        await durable.Store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: false), TestCancellationToken);
        await durable.Store.CreateUserAsync(Csv, new ScimUserCreate("one", Active: true), TestCancellationToken);

        // Act
        var progress = await durable.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.False(
            durable
                .Receiver
                .Payload
                .GetProperty("effectiveActive")
                .GetBoolean());

        Assert.False(durable.Receiver.Payload.TryGetProperty("contributions", out _));
        Assert.Equal(
            1,
            Assert.Single(durable.Receiver.Delivered)
                .Sequence);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DispatchAsync_TargetNoLongerAuthorized_BlocksTheNextEffectOfTheSameStream(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        db.ChangeTracker.QueryTrackingBehavior = tracking;
        await using var durable = DurableProjection.Start(
            db,
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] });

        await durable.Store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: false), TestCancellationToken);
        await durable.Store.CreateUserAsync(Csv, new ScimUserCreate("one", Active: true), TestCancellationToken);
        RequireOutcome(ScimDeliveryProgress.Confirmed, await durable.Dispatcher.DispatchAsync(TestCancellationToken));
        durable.Receiver.Authorized = false;

        // Act
        var progress = await durable.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        var delivered = Assert.Single(durable.Receiver.Delivered);
        var authorization = durable.Receiver.LastAuthorization;
        Assert.NotNull(authorization);
        Assert.Equal(2, authorization.Sequence);
        Assert.Equal(delivered.ResourceId, authorization.ResourceId);
        Assert.Equal("account-admin", authorization.Source);
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    public async Task DispatchAsync_FirstEffectAfterADeferredDelete_CarriesNoDeletionOrigin(
        int databaseLevel,
        int efLevel,
        bool releaseDeletion,
        bool releaseRightsOrigins
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var durable = DurableProjection.Start(db, DeferredDeletion(releaseDeletion), releaseRightsOrigins);
        await ArrangeDeferredDeleteAsync(durable, db);

        // Act
        var progress = await durable.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.False(durable.Receiver.Payload.TryGetProperty("deletionOrigin", out _));
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    public async Task DispatchAsync_DeferredDeletionMarker_CarriesTheJournalTimeAndOnlyTheReleasedOrigins(
        int databaseLevel,
        int efLevel,
        bool releaseDeletion,
        bool releaseRightsOrigins
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var durable = DurableProjection.Start(db, DeferredDeletion(releaseDeletion), releaseRightsOrigins);
        var deleted = await ArrangeDeferredDeleteAsync(durable, db);
        RequireOutcome(ScimDeliveryProgress.Confirmed, await durable.Dispatcher.DispatchAsync(TestCancellationToken));

        // Act
        var progress = await durable.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        var payload = durable.Receiver.Payload;
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.True(
            payload
                .GetProperty("signalDeletionMarker")
                .GetBoolean());

        Assert.Equal(
            deleted.Journal.ChangedUtcTicks,
            payload
                .GetProperty("changed")
                .GetDateTimeOffset()
                .UtcTicks);

        Assert.Equal(releaseDeletion, payload.TryGetProperty("deletionOrigin", out _));
        Assert.Equal(releaseRightsOrigins, payload.TryGetProperty("contributions", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeferredDeletionMarkerWithAReleasedOrigin_NamesTheSourceAndUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var durable = DurableProjection.Start(db, DeferredDeletion(releaseDeletion: true));
        var deleted = await ArrangeDeferredDeleteAsync(durable, db);
        RequireOutcome(ScimDeliveryProgress.Confirmed, await durable.Dispatcher.DispatchAsync(TestCancellationToken));

        // Act
        await durable.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        var origin = durable.Receiver.Payload.GetProperty("deletionOrigin");
        Assert.Equal(
            Hr.SourceId,
            origin
                .GetProperty("SourceId")
                .GetString());

        Assert.Equal(
            deleted.User,
            origin
                .GetProperty("UserId")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_DurableLinkResumption_WaitsForThePriorDetachAndForTheConfirmedTargetEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var durable = DurableProjection.Start(
            db,
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] });

        var resume = await ArrangeDurableResumeAsync(durable);
        var receiver = durable.Receiver;

        // Act
        // WHY: The durable resume is a state sequence: it first waits for the effect of the detachment, then for
        // the projection of the restored link, then for a target proof, and only then confirms with that proof.
        var unresolved = await resume.AdvanceAsync();
        await durable.Dispatcher.DispatchAsync(TestCancellationToken);
        var waiting = await resume.AdvanceAsync();
        var poll = await resume.AdvanceAsync();
        var deliveredBeforeProjection = receiver.Delivered.Count;
        await durable.Dispatcher.DispatchAsync(TestCancellationToken);
        receiver.ProofAvailable = false;
        var unproven = await resume.AdvanceAsync();
        receiver.ProofAvailable = true;
        var final = await resume.AdvanceAsync();

        // Assert
        Assert.Equal("prior-effects-unresolved", unresolved.Blocker);
        Assert.Equal(ScimResumeState.AwaitingProjection, waiting.State);
        Assert.Equal(ScimResumeState.AwaitingProjection, poll.State);
        Assert.Equal(waiting.Receipt, poll.Receipt);
        Assert.Equal(2, deliveredBeforeProjection);
        Assert.Equal("target-proof-unavailable", unproven.Blocker);
        Assert.Equal(ScimResumeState.Confirmed, final.State);
        Assert.NotNull(final.Receipt);
        Assert.Equal(receiver.Evidence, final.Receipt.Evidence);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_DurableLinkResumptionOfALinkedTenantUser_ConfirmsWithTheTargetProof(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var durable = DurableProjection.Start(
            db,
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] });

        var resume = await ArrangeDurableResumeAsync(durable, PartnerHr);
        await resume.AdvanceAsync();
        await durable.Dispatcher.DispatchAsync(TestCancellationToken);
        await resume.AdvanceAsync();
        await durable.Dispatcher.DispatchAsync(TestCancellationToken);

        // Act
        var final = await resume.AdvanceAsync();

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, final.State);
    }

    private static ScimAccountPolicy DeferredDeletion(
        bool releaseDeletion
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        DeletionMarker = ScimAccountDeletionMarker.OnFinalDeletion,
        ReleaseDeletionOriginToTarget = releaseDeletion,
    };

    private static async Task<(string User, ScimJournalEntry Journal)> ArrangeDeferredDeleteAsync(
        DurableProjection durable,
        Db db
    )
    {
        var id = (await durable.Store.CreateUserAsync(Hr, new ScimUserCreate("source"), TestCancellationToken)).Id;
        await durable.Store.DeleteAsync(Hr, ScimIdentityResourceTypes.User, id, null, TestCancellationToken);
        var journal = await db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(entry => entry.ResourceId == id && entry.Operation == "delete", TestCancellationToken);

        return (id, journal);
    }

    /// <summary>
    /// Confirms the creation effect, detaches the link and accepts an intent that resumes it; the returned resume
    /// advances that intent.
    /// </summary>
    private static async Task<DurableResume> ArrangeDurableResumeAsync(
        DurableProjection durable,
        ScimProvisioningScope? source = null
    )
    {
        var scope = source ?? Hr;
        var admin = durable.Services.GetRequiredService<ScimAccountAdministration<Db>>();
        var recovery = new EfScimManagementRecovery<Db>(
            durable.Store,
            durable.Services.GetServices<IScimRecoveryArea<Db>>());

        var user = (await durable.Store.CreateUserAsync(
            scope,
            new ScimUserCreate("one", Active: true),
            TestCancellationToken)).Id;

        RequireOutcome(ScimDeliveryProgress.Confirmed, await durable.Dispatcher.DispatchAsync(TestCancellationToken));
        var active = await admin.InspectAsync(scope, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        await admin.DetachAsync(scope, "app", user, active.Revision, TestCancellationToken);
        var suspended = await admin.InspectAsync(scope, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The detached link is missing.");

        var target = ScimAccountRecoveryTargets.ResumeLink("app", user, suspended);
        var intent = new ScimResumeIntent(Guid.NewGuid(), "restore-owned-link", [target]);
        await recovery.AcceptAsync(scope, intent, TestCancellationToken);

        return new DurableResume(recovery, intent, target, scope);
    }

    /// <summary>An accepted resume intent and the recovery that advances it.</summary>
    private sealed class DurableResume
    {
        private readonly ScimResumeIntent _intent;
        private readonly EfScimManagementRecovery<Db> _recovery;
        private readonly ScimProvisioningScope _scope;
        private readonly ScimResumeTarget _target;

        internal DurableResume(
            EfScimManagementRecovery<Db> recovery,
            ScimResumeIntent intent,
            ScimResumeTarget target,
            ScimProvisioningScope scope
        )
        {
            _recovery = recovery;
            _intent = intent;
            _target = target;
            _scope = scope;
        }

        internal Task<ScimResumeProgress> AdvanceAsync() => _recovery.AdvanceAsync(
            _scope,
            _intent.OperationId,
            _target,
            TestCancellationToken);
    }

    /// <summary>The durable account projection of one case, registered on the case context with its receiver.</summary>
    private sealed class DurableProjection : IAsyncDisposable
    {
        private readonly IServiceScope _access;
        private readonly ServiceProvider _provider;

        private DurableProjection(
            ServiceProvider provider
        )
        {
            _provider = provider;
            _access = provider.CreateScope();
        }

        internal IServiceProvider Services => _access.ServiceProvider;

        internal EfScimStore<Db> Store => Services.GetRequiredService<EfScimStore<Db>>();

        internal Receiver Receiver => Services.GetRequiredService<Receiver>();

        internal IScimDeliveryDispatcher Dispatcher => Services
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(Services);

        public ValueTask DisposeAsync()
        {
            _access.Dispose();
            return _provider.DisposeAsync();
        }

        internal static DurableProjection Start(
            Db db,
            ScimAccountPolicy policy,
            bool releaseRightsOrigins = false
        )
        {
            var services = new ServiceCollection()
                .AddSingleton(db)
                .AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>()
                .AddSingleton(TimeProvider.System)
                .AddScoped<EfScimStore<Db>>()
                .AddSingleton(new Host { Automatic = true })
                .AddSingleton(new Receiver());

            services.AddScimDurableAccountProjection<Db, Host, Receiver>(policy, "account-admin", releaseRightsOrigins);

            return new DurableProjection(services.BuildServiceProvider());
        }
    }
}
