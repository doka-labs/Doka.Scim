using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task DetachAsync_StaleRevisionAfterADeletionOrDetachment_Returns412(
        int databaseLevel,
        int efLevel,
        bool deleteFirst
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var ended = await ArrangeEndedLinkAsync(db, deleteFirst);
        await using var reopened = Create(database, connection);
        var current = new ScimAccountAdministration<Db>(CreateStore(reopened, ended.Mapping), [ended.Mapping]);

        // Act
        var error = await Record.ExceptionAsync(() => current.DetachAsync(
            Hr,
            "app",
            ended.User,
            ended.OriginalRevision,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(true, true, false)]
    [DatabaseLines(false, false, true)]
    public async Task DetachAsync_CurrentRevisionAfterADeletionOrDetachment_KeepsTheEndedLink(
        int databaseLevel,
        int efLevel,
        bool deleteFirst,
        bool deleted,
        bool detached
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var ended = await ArrangeEndedLinkAsync(db, deleteFirst);
        await using var reopened = Create(database, connection);
        var current = new ScimAccountAdministration<Db>(CreateStore(reopened, ended.Mapping), [ended.Mapping]);

        // Act
        var revision = await current.DetachAsync(Hr, "app", ended.User, ended.Link.Revision, TestCancellationToken);

        // Assert
        Assert.Equal(ended.Link.Revision, revision);
        var after = await reopened
            .Set<ScimAccountLink>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(deleted, after.Deleted);
        Assert.Equal(detached, after.Detached);
        Assert.Equal(ended.Link.LastOperation, after.LastOperation);
        Assert.Equal(ended.Link.LastActor, after.LastActor);
        Assert.Equal(
            ended.Events,
            await reopened
                .Set<ScimAccountEvent>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_UserOfADetachedLink_MarksTheLinkDeletedAtTheNextRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var ended = await ArrangeEndedLinkAsync(db, deleteFirst: false);
        await using var reopened = Create(database, connection);
        var current = new ScimAccountAdministration<Db>(CreateStore(reopened, ended.Mapping), [ended.Mapping]);
        RequireOutcome(
            ended.Link.Revision,
            await current.DetachAsync(Hr, "app", ended.User, ended.Link.Revision, TestCancellationToken));

        // Act
        await CreateStore(db, ended.Mapping)
            .DeleteAsync(Hr, ScimIdentityResourceTypes.User, ended.User, null, TestCancellationToken);

        // Assert
        var deleted = await reopened
            .Set<ScimAccountLink>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.True(deleted.Deleted);
        Assert.False(deleted.Detached);
        Assert.Equal(ended.Link.Revision + 1, deleted.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_AutomaticallyLinkedAccount_StopsItsEffectiveState(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var mapping = new ScimAccountMapping<Db>(
            ScimAccountProjectionValues.ResumePolicy,
            new Host { Automatic = true },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one"), TestCancellationToken)).Id;
        var linked = await admin.InspectAsync(Hr, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        RequireOutcome(true, linked.DesiredActive);

        // Act
        await admin.DetachAsync(Hr, "app", user, linked.Revision, TestCancellationToken);

        // Assert
        Assert.False((await db.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetStatus_DetachedUserAfterARestart_ResolvesNoAccountAndStaysDetached(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var detached = await ArrangeDetachedAsync(database, connection);
        await using var reload = Create(database, connection);
        var restarted = new ScimAccountMapping<Db>(
            ScimAccountProjectionValues.ResumePolicy,
            detached.Host,
            TimeProvider.System);

        var current = CreateStore(reload, restarted);
        var previous = detached.Host.Resolutions;

        // Act
        await SetStatus(current, Hr, detached.User, true);

        // Assert
        Assert.Equal(previous, detached.Host.Resolutions);
        var decision = await new ScimAccountAdministration<Db>(current, [restarted]).InspectAsync(
            Hr,
            "app",
            detached.User,
            TestCancellationToken);

        Assert.NotNull(decision);
        Assert.True(decision.Detached);
        Assert.False(decision.DesiredActive);
        Assert.False((await reload.Accounts.SingleAsync(TestCancellationToken)).Marker);
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_RevisionOlderThanTheDetachment_Returns412(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var detached = await ArrangeDetachedAsync(database, connection);
        await using var stale = Create(database, connection);
        var restarted = new ScimAccountMapping<Db>(
            ScimAccountProjectionValues.ResumePolicy,
            detached.Host,
            TimeProvider.System);

        var staleAdmin = new ScimAccountAdministration<Db>(CreateStore(stale, restarted), [restarted]);

        // Act
        var error = await Record.ExceptionAsync(() => staleAdmin.LinkAsync(
            Hr,
            "app",
            detached.User,
            Account,
            detached.Tombstone - 1,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ResumeOfTheDetachedLinkAccepted_ConfirmsAndRepeatsTheSameReceipt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var detached = await ArrangeDetachedAsync(database, connection);
        await using var reload = Create(database, connection);
        var resume = await ArrangeResumeAsync(reload, detached);

        // Act
        // WHY: The resume is a state sequence: the preview runs before acceptance, a competing intent is accepted
        // beside it, the first advance confirms and an accepted repeat of the same intent advances to the same receipt.
        var impact = await resume.Recovery.PreviewAsync(Hr, resume.Target, TestCancellationToken);
        await resume.Recovery.AcceptAsync(Hr, resume.Intent, TestCancellationToken);
        await resume.Recovery.AcceptAsync(Hr, resume.Competing, TestCancellationToken);
        var result = await resume.Recovery.AdvanceAsync(
            Hr,
            resume.Intent.OperationId,
            resume.Target,
            TestCancellationToken);

        await resume.Recovery.AcceptAsync(Hr, resume.Intent, TestCancellationToken);
        var repeat = await resume.Recovery.AdvanceAsync(
            Hr,
            resume.Intent.OperationId,
            resume.Target,
            TestCancellationToken);

        // Assert
        Assert.Empty(impact.Blockers);
        Assert.Contains("restore-existing-link", impact.Effects);
        Assert.Equal(ScimResumeState.Confirmed, result.State);
        Assert.Equal(result.Receipt, repeat.Receipt);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_CompetingResumeAfterTheLinkWasRestored_IsBlockedWithoutAChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var detached = await ArrangeDetachedAsync(database, connection);
        await using var reload = Create(database, connection);
        var resume = await ArrangeResumeAsync(reload, detached);
        var rebound = await ArrangeRestoredAsync(resume, detached.User);

        // Act
        var blocked = await resume.Recovery.AdvanceAsync(
            Hr,
            resume.Competing.OperationId,
            resume.Target,
            TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.Blocked, blocked.State);
        Assert.Equal("prior-link-unavailable", blocked.Blocker);
        Assert.Null(blocked.Receipt);
        Assert.Equal(
            rebound,
            await resume.Administration.InspectAsync(Hr, "app", detached.User, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_ResumeOfAnAlreadyRestoredLink_ReportsThePriorLinkUnavailable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var detached = await ArrangeDetachedAsync(database, connection);
        await using var reload = Create(database, connection);
        var resume = await ArrangeResumeAsync(reload, detached);
        var rebound = await ArrangeRestoredAsync(resume, detached.User);
        var currentLink = resume.Target with
        {
            DecisionRevision = rebound.Revision,
            TargetRevision = rebound.TargetRevision
            ?? throw new InvalidOperationException("The arranged link has no target revision."),
        };

        // Act
        var preview = await resume.Recovery.PreviewAsync(Hr, currentLink, TestCancellationToken);

        // Assert
        Assert.Contains("prior-link-unavailable", preview.Blockers);
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_ReconcileOfTheRestoredLinksGeneration_ReportsTheFenceOrGenerationBlocker(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var detached = await ArrangeDetachedAsync(database, connection);
        await using var reload = Create(database, connection);
        var resume = await ArrangeResumeAsync(reload, detached);
        await ArrangeRestoredAsync(resume, detached.User);
        var transition = await resume.Administration.PreviewAsync(Hr, "app", Account, TestCancellationToken);
        var sameGeneration = ScimAccountRecoveryTargets.Reconcile("app", transition);

        // Act
        var preview = await resume.Recovery.PreviewAsync(Hr, sameGeneration, TestCancellationToken);

        // Assert
        Assert.Contains("account-fence-or-generation", preview.Blockers);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_UserOfTheRestoredLink_StopsTheAccountAndKeepsItsLocalRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var detached = await ArrangeDetachedAsync(database, connection);
        await using var reload = Create(database, connection);
        var resume = await ArrangeResumeAsync(reload, detached);
        await ArrangeRestoredAsync(resume, detached.User);
        RequireOutcome(true, (await reload.Accounts.SingleAsync(TestCancellationToken)).Effective);

        // Act
        await resume.Store.DeleteAsync(Hr, ScimIdentityResourceTypes.User, detached.User, null, TestCancellationToken);

        // Assert
        var local = await reload.Accounts.SingleAsync(TestCancellationToken);
        Assert.False(local.Effective);
        Assert.True(local.LocalRight);
        Assert.False(local.Marker);
    }

    private static async Task<EndedLink> ArrangeEndedLinkAsync(
        Db db,
        bool deleteFirst
    )
    {
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            new Host { Automatic = true },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("bound"), TestCancellationToken)).Id;
        var original = await admin.InspectAsync(Hr, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        if (deleteFirst)
        {
            await store.DeleteAsync(Hr, ScimIdentityResourceTypes.User, user, null, TestCancellationToken);
        }
        else
        {
            await admin.DetachAsync(Hr, "app", user, original.Revision, TestCancellationToken);
        }

        var link = await db
            .Set<ScimAccountLink>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        var events = await db
            .Set<ScimAccountEvent>()
            .CountAsync(TestCancellationToken);

        return new EndedLink(mapping, user, original.Revision, link, events);
    }

    private static async Task<DetachedLink> ArrangeDetachedAsync(
        ScimTestDatabase database,
        DbConnection connection
    )
    {
        var host = new Host { Automatic = true };
        await using var db = Create(database, connection);
        var mapping = new ScimAccountMapping<Db>(ScimAccountProjectionValues.ResumePolicy, host, TimeProvider.System);
        var store = CreateStore(db, mapping);
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one"), TestCancellationToken)).Id;
        var linked = await admin.InspectAsync(Hr, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        var tombstone = await admin.DetachAsync(Hr, "app", user, linked.Revision, TestCancellationToken);

        return new DetachedLink(host, user, tombstone);
    }

    /// <summary>
    /// Restarts the mapping, lets the source report the user active again and prepares two resume intents.
    /// </summary>
    private static async Task<ResumeStage> ArrangeResumeAsync(
        Db reload,
        DetachedLink detached
    )
    {
        var again = new ScimAccountMapping<Db>(
            ScimAccountProjectionValues.ResumePolicy,
            detached.Host,
            TimeProvider.System);

        var current = CreateStore(reload, again);
        var administration = new ScimAccountAdministration<Db>(current, [again]);
        await SetStatus(current, Hr, detached.User, true);
        var decision = await administration.InspectAsync(Hr, "app", detached.User, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        var recovery = new EfScimManagementRecovery<Db>(current, [new ScimAccountRecovery<Db>(reload, [again])]);
        var target = ScimAccountRecoveryTargets.ResumeLink("app", detached.User, decision);

        return new ResumeStage(
            current,
            administration,
            recovery,
            target,
            new ScimResumeIntent(Guid.NewGuid(), "restore-link", [target]),
            new ScimResumeIntent(Guid.NewGuid(), "restore-link", [target]));
    }

    /// <summary>
    /// Accepts both intents and confirms the first, which restores the link; returns the restored link.
    /// </summary>
    private static async Task<ScimAccountLinkState> ArrangeRestoredAsync(
        ResumeStage resume,
        string user
    )
    {
        await resume.Recovery.AcceptAsync(Hr, resume.Intent, TestCancellationToken);
        await resume.Recovery.AcceptAsync(Hr, resume.Competing, TestCancellationToken);
        var result = await resume.Recovery.AdvanceAsync(
            Hr,
            resume.Intent.OperationId,
            resume.Target,
            TestCancellationToken);

        RequireOutcome(ScimResumeState.Confirmed, result.State);

        return await resume.Administration.InspectAsync(Hr, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The restored link is missing.");
    }

    /// <summary>A link that ended through a deletion or a detachment, with the state before the case acts.</summary>
    private sealed record EndedLink(
        ScimAccountMapping<Db> Mapping,
        string User,
        long OriginalRevision,
        ScimAccountLink Link,
        int Events
    );

    /// <summary>A user whose automatic link was detached in a context that is closed again.</summary>
    private sealed record DetachedLink(
        Host Host,
        string User,
        long Tombstone
    );

    /// <summary>
    /// The restarted store, its administration and recovery, and the resume intents of the detached link.
    /// </summary>
    private sealed record ResumeStage(
        EfScimStore<Db> Store,
        ScimAccountAdministration<Db> Administration,
        EfScimManagementRecovery<Db> Recovery,
        ScimResumeTarget Target,
        ScimResumeIntent Intent,
        ScimResumeIntent Competing
    );
}
