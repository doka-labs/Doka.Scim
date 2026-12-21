using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task SetMembers_MappedGroupsOfBothSources_GrantsTheMappedAndInheritedRightsOnly(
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
        var shared = await ArrangeSharedAccountAsync(db);

        // Act
        await SetMembers(shared.Store, Hr, shared.GroupHr, "hr-readers", shared.HrUser);
        await SetMembers(shared.Store, Hr, shared.GroupOuter, "outer", shared.GroupHr);
        await SetMembers(shared.Store, Csv, shared.GroupCsv, "csv-readers", shared.CsvUser);

        // Assert
        var rights = await ProviderRights(db);
        Assert.Equal(["manager", "reader"], rights);
        Assert.DoesNotContain("billing", rights);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task SetStatus_SourcesChangeUnderALocalOverride_KeepLocalRightsAndOtherSourceContributions(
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
        var shared = await ArrangeLockedSharedAccountAsync(db);
        var local = shared.Local;

        // Act
        // WHY: The status handover is a state sequence: each source change is applied on top of the previous one,
        // and the local override, the local right and the contributions of the other source must survive every step.
        await SetStatus(shared.Store, Hr, shared.HrUser, false);
        var afterHrInactive = (local.Effective, local.LocalRight, Rights: await ProviderRights(db));
        await SetStatus(shared.Store, Hr, shared.HrUser, null);
        var paused = await shared.Admin.InspectAsync(Hr, "app", shared.HrUser, TestCancellationToken);
        var unset = await shared.Store.GetAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            shared.HrUser,
            TestCancellationToken);

        await SetStatus(shared.Store, Csv, shared.CsvUser, false);
        var afterCsvInactive = (local.LocalRight, Rights: await ProviderRights(db));
        await SetStatus(shared.Store, Hr, shared.HrUser, true);
        var afterHrActive = (local.Effective, Rights: await ProviderRights(db));
        await SetStatus(shared.Store, Csv, shared.CsvUser, true);
        await shared.Store.DeleteAsync(Hr, ScimIdentityResourceTypes.User, shared.HrUser, null, TestCancellationToken);

        // Assert
        Assert.False(afterHrInactive.Effective);
        Assert.True(afterHrInactive.LocalRight);
        Assert.Equal(["reader"], afterHrInactive.Rights);
        Assert.NotNull(paused);
        Assert.True(paused.ContributionsPaused);
        Assert.False(paused.DesiredActive);
        Assert.True(paused.LocalStatusOverride);
        Assert.NotNull(unset);
        Assert.False(unset.Resource.TryGetProperty("active", out _));
        Assert.True(afterCsvInactive.LocalRight);
        Assert.Empty(afterCsvInactive.Rights);
        Assert.False(afterHrActive.Effective);
        Assert.Equal(["manager", "reader"], afterHrActive.Rights);
        Assert.Empty(
            await db
                .Set<ScimJournalEntry>()
                .Where(r => r.Operation == "override")
                .ToArrayAsync(TestCancellationToken));

        Assert.True(
            await db
                .Set<ScimAccountEvent>()
                .AnyAsync(r => r.Reason == "override", TestCancellationToken));

        await using var verify = Create(database, connection);
        var retained = await verify
            .Accounts
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.True(retained.LocalRight);
        Assert.True(retained.SecurityLocked);
        Assert.False(retained.Effective);
        Assert.Equal(["reader"], await ProviderRights(verify));
        var contribution = Assert.Single(
            await verify
                .Set<ScimAccountRight>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));

        Assert.Equal((shared.GroupCsv, "csv-read"), (contribution.GroupId, contribution.MappingId));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PendingGenerationAsync_NewGenerationOfTheMapping_ListsTheLinkedAccount(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var generation = await ArrangeGrantedGenerationAsync(db, tracking);

        // Act
        var pending = await generation.Admin.PendingGenerationAsync(Hr, "app", 50, TestCancellationToken);

        // Assert
        Assert.Equal(Account, Assert.Single(pending));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PreviewAsync_NewGenerationWithReleasedGrants_ListsTheChangeWithoutApplyingIt(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var generation = await ArrangeGrantedGenerationAsync(db, tracking);

        // Act
        var preview = await generation.Admin.PreviewAsync(Hr, "app", Account, TestCancellationToken);

        // Assert
        Assert.Equal(["new"], preview.AddedRights);
        Assert.Equal(["old"], preview.RemovedRights);
        Assert.Equal(["old"], await ProviderRights(db));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task AdvanceAsync_ApprovedGeneration_ReplacesTheReleasedGrantsAndHandsOverTheStatus(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var generation = await ArrangeGrantedGenerationAsync(db, tracking);
        var preview = await generation.Admin.PreviewAsync(Hr, "app", Account, TestCancellationToken);
        var recovery = new EfScimManagementRecovery<Db>(
            CreateStore(db, generation.Second),
            [new ScimAccountRecovery<Db>(db, [generation.Second])]);

        var target = ScimAccountRecoveryTargets.Reconcile("app", preview);
        var intent = new ScimResumeIntent(Guid.NewGuid(), "mapping-revision", [target]);

        // Act
        // WHY: Approving a generation is the accepted intent followed by its advance; the advance applies it.
        await recovery.AcceptAsync(Hr, intent, TestCancellationToken);
        var result = await recovery.AdvanceAsync(Hr, intent.OperationId, target, TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, result.State);
        Assert.Equal(["new"], await ProviderRights(db));
        Assert.Empty(await generation.Admin.PendingGenerationAsync(Hr, "app", 50, TestCancellationToken));
        Assert.True((await db.Accounts.SingleAsync(TestCancellationToken)).Administrative);
        Assert.NotNull(generation.Host.Last);
        Assert.True(generation.Host.Last.HandoverStatus);
        var decision = await generation.Admin.InspectAsync(Hr, "app", generation.User, TestCancellationToken);
        Assert.NotNull(decision);
        Assert.Null(decision.DesiredActive);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task SetStatus_InactiveAfterTheStatusHandover_LeavesTheAccountEffective(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var generation = await ArrangeHandedOverGenerationAsync(db, tracking);

        // Act
        await SetStatus(CreateStore(db, generation.Second), Hr, generation.User, false);

        // Assert
        Assert.True((await db.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ReconcileAsync_GenerationTakingTheStatusBack_StopsTheAccountAndKeepsItsLocalRight(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var generation = await ArrangeHandedOverGenerationAsync(db, tracking);
        await SetStatus(CreateStore(db, generation.Second), Hr, generation.User, false);
        var third = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 3, "hr", [])
            {
                LinkedTenants = ["partner"],
                PauseWhenInactive = false,
            },
            generation.Host,
            TimeProvider.System);

        var resume = new ScimAccountAdministration<Db>(CreateStore(db, third), [third]);
        var prior = await resume.InspectAsync(Hr, "app", generation.User, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        var revision = prior.TargetRevision ?? throw new InvalidOperationException("The link has no target revision.");

        // Act
        await resume.ReconcileAsync(Hr, "app", Account, revision, TestCancellationToken);

        // Assert
        var local = await db.Accounts.SingleAsync(TestCancellationToken);
        Assert.False(local.Effective);
        Assert.True(local.LocalRight);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_GenerationWithoutAStatusSourceUnderAnOverride_KeepsTheAccountEffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var overridden = await ArrangeOverriddenAccountAsync(db);

        // Act
        await overridden.Stopped.ReconcileAsync(Hr, "app", Account, overridden.Revision, TestCancellationToken);

        // Assert
        var local = await db.Accounts.SingleAsync(TestCancellationToken);
        Assert.False(local.Administrative);
        Assert.True(local.Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetStatusOverrideAsync_ClearedAfterTheHandover_UsesTheCurrentLocalBaseline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var overridden = await ArrangeOverriddenAccountAsync(db);
        var revision = await overridden.Stopped.ReconcileAsync(
            Hr,
            "app",
            Account,
            overridden.Revision,
            TestCancellationToken);

        var local = await db.Accounts.SingleAsync(TestCancellationToken);
        local.Administrative = true;
        local.SecurityLocked = true;
        await db.SaveChangesAsync(TestCancellationToken);

        // Act
        await overridden.Stopped.SetStatusOverrideAsync(
            Hr,
            "app",
            Account,
            null,
            revision,
            null,
            TestCancellationToken);

        // Assert
        var applied = overridden.Host.Last;
        Assert.NotNull(applied);
        Assert.True(applied.AdministrativeActive);
        Assert.False(applied.EffectiveActive);
        Assert.Null(applied.DesiredActive);
        var user = await overridden.Store.GetAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            overridden.User,
            TestCancellationToken);

        Assert.NotNull(user);
        Assert.False(
            user
                .Resource
                .GetProperty("active")
                .GetBoolean());
    }

    private static async Task<SharedAccount> ArrangeSharedAccountAsync(
        Db db
    )
    {
        var bare = CreateStore(db);
        var groupHr = (await bare.CreateGroupAsync(Hr, new ScimGroupCreate("hr-readers"), TestCancellationToken)).Id;
        var groupCsv = (await bare.CreateGroupAsync(Csv, new ScimGroupCreate("csv-readers"), TestCancellationToken)).Id;
        var groupOuter = (await bare.CreateGroupAsync(Hr, new ScimGroupCreate("outer"), TestCancellationToken)).Id;
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                "hr",
                [
                    new ScimGroupRight("hr", groupHr, "hr-read", "reader"),
                    new ScimGroupRight("csv", groupCsv, "csv-read", "reader", Tenant: "partner"),
                    new ScimGroupRight("hr", groupOuter, "manager-map", "manager", true),
                    new ScimGroupRight("hr", groupOuter, "non-inherited", "billing"),
                ]) { LinkedTenants = ["partner"] },
            new Host(),
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        var hr = (await store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: true), TestCancellationToken)).Id;
        var csv = (await store.CreateUserAsync(Csv, new ScimUserCreate("one", Active: true), TestCancellationToken)).Id;
        await admin.LinkAsync(Hr, "app", hr, Account, 0, TestCancellationToken);
        await admin.LinkAsync(Csv, "app", csv, Account, 0, TestCancellationToken);
        var local = await db
            .Accounts
            .AsTracking()
            .SingleAsync(TestCancellationToken);

        return new SharedAccount(
            store,
            admin,
            groupHr,
            groupCsv,
            groupOuter,
            hr,
            csv,
            local);
    }

    /// <summary>Adds the memberships, sets a local status override and locks the local account.</summary>
    private static async Task<SharedAccount> ArrangeLockedSharedAccountAsync(
        Db db
    )
    {
        var shared = await ArrangeSharedAccountAsync(db);
        await SetMembers(shared.Store, Hr, shared.GroupHr, "hr-readers", shared.HrUser);
        await SetMembers(shared.Store, Hr, shared.GroupOuter, "outer", shared.GroupHr);
        await SetMembers(shared.Store, Csv, shared.GroupCsv, "csv-readers", shared.CsvUser);
        var active = await shared.Admin.InspectAsync(Hr, "app", shared.HrUser, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        await shared.Admin.SetStatusOverrideAsync(
            Hr,
            "app",
            Account,
            true,
            active.TargetRevision ?? throw new InvalidOperationException("The link has no target revision."),
            null,
            TestCancellationToken);

        shared.Local.SecurityLocked = true;
        await db.SaveChangesAsync(TestCancellationToken);

        return shared;
    }

    private static async Task<GrantedGeneration> ArrangeGrantedGenerationAsync(
        Db db,
        QueryTrackingBehavior tracking
    )
    {
        var group = (await CreateStore(db)
            .CreateGroupAsync(Hr, new ScimGroupCreate("bound"), TestCancellationToken)).Id;

        db.ChangeTracker.QueryTrackingBehavior = tracking;
        var host = new Host { Automatic = true };
        var first = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", [new ScimGroupRight("hr", group, "rule", "old")])
            {
                LinkedTenants = ["partner"],
            },
            host,
            TimeProvider.System);

        var store = CreateStore(db, first);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: false), TestCancellationToken))
            .Id;

        await SetMembers(store, Hr, group, "bound", user);
        await SetStatus(store, Hr, user, true);
        RequireSequence(["old"], await ProviderRights(db));
        var second = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 2, null, [new ScimGroupRight("hr", group, "rule", "new")])
            {
                LinkedTenants = ["partner"],
            },
            host,
            TimeProvider.System);

        return new GrantedGeneration(
            host,
            second,
            new ScimAccountAdministration<Db>(CreateStore(db, second), [second]),
            user);
    }

    /// <summary>Approves the second generation through the recovery, which hands the status over.</summary>
    private static async Task<GrantedGeneration> ArrangeHandedOverGenerationAsync(
        Db db,
        QueryTrackingBehavior tracking
    )
    {
        var generation = await ArrangeGrantedGenerationAsync(db, tracking);
        var preview = await generation.Admin.PreviewAsync(Hr, "app", Account, TestCancellationToken);
        var recovery = new EfScimManagementRecovery<Db>(
            CreateStore(db, generation.Second),
            [new ScimAccountRecovery<Db>(db, [generation.Second])]);

        var target = ScimAccountRecoveryTargets.Reconcile("app", preview);
        var intent = new ScimResumeIntent(Guid.NewGuid(), "mapping-revision", [target]);
        await recovery.AcceptAsync(Hr, intent, TestCancellationToken);
        var result = await recovery.AdvanceAsync(Hr, intent.OperationId, target, TestCancellationToken);
        RequireOutcome(ScimResumeState.Confirmed, result.State);

        return generation;
    }

    private static async Task<OverriddenAccount> ArrangeOverriddenAccountAsync(
        Db db
    )
    {
        var host = new Host { Automatic = true };
        var first = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        var store = CreateStore(db, first);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: false), TestCancellationToken))
            .Id;

        var admin = new ScimAccountAdministration<Db>(store, [first]);
        var state = await admin.InspectAsync(Hr, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        var revision = await admin.SetStatusOverrideAsync(
            Hr,
            "app",
            Account,
            true,
            state.TargetRevision ?? throw new InvalidOperationException("The link has no target revision."),
            null,
            TestCancellationToken);

        var other = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 2, null, []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        return new OverriddenAccount(
            host,
            store,
            new ScimAccountAdministration<Db>(CreateStore(db, other), [other]),
            user,
            revision);
    }

    /// <summary>The groups and users of two sources that share one local account, with the mapping of both.</summary>
    private sealed record SharedAccount(
        EfScimStore<Db> Store,
        ScimAccountAdministration<Db> Admin,
        string GroupHr,
        string GroupCsv,
        string GroupOuter,
        string HrUser,
        string CsvUser,
        LocalAccount Local
    );

    /// <summary>
    /// A user granted the right of the first generation, the second generation and its administration.
    /// </summary>
    private sealed record GrantedGeneration(
        Host Host,
        ScimAccountMapping<Db> Second,
        ScimAccountAdministration<Db> Admin,
        string User
    );

    /// <summary>
    /// A user with a local status override, a generation without a status source and its administration.
    /// </summary>
    private sealed record OverriddenAccount(
        Host Host,
        EfScimStore<Db> Store,
        ScimAccountAdministration<Db> Stopped,
        string User,
        long Revision
    );
}
