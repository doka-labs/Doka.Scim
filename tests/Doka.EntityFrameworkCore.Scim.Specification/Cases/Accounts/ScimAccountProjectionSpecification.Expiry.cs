using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ExpireDueAsync_BeforeTheOverrideExpires_ExpiresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var expiring = await ArrangeExpiringOverrideAsync(db);

        // Act
        var expired = await expiring.Worker.ExpireDueAsync(10, TestCancellationToken);

        // Assert
        Assert.Equal(0, expired);
        Assert.True((await db.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExpireDueAsync_AfterTheOverrideExpired_StopsTheAccountWithoutAnotherScimWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var expiring = await ArrangeExpiringOverrideAsync(db);
        expiring.Clock.Utc = expiring.Clock.Utc.AddMinutes(1);

        // Act
        var expired = await expiring.Worker.ExpireDueAsync(10, TestCancellationToken);

        // Assert
        Assert.Equal(1, expired);
        Assert.False((await db.Accounts.SingleAsync(TestCancellationToken)).Effective);
        var user = await expiring.Store.GetAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            expiring.User,
            TestCancellationToken);

        Assert.NotNull(user);
        Assert.Equal(1, user.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExpireDueAsync_OverrideOfALinkedTenantUserExpired_StopsTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var expiring = await ArrangeExpiringOverrideAsync(db, PartnerHr);
        expiring.Clock.Utc = expiring.Clock.Utc.AddMinutes(1);

        // Act
        var expired = await expiring.Worker.ExpireDueAsync(10, TestCancellationToken);

        // Assert
        Assert.Equal(
            (1, false, "partner"),
            (expired, (await db.Accounts.SingleAsync(TestCancellationToken)).Effective, expiring.Host.LastTenant));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExpireDueAsync_OverrideAlreadyExpired_ExpiresNothingAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var expiring = await ArrangeExpiringOverrideAsync(db);
        expiring.Clock.Utc = expiring.Clock.Utc.AddMinutes(1);
        RequireOutcome(1, await expiring.Worker.ExpireDueAsync(10, TestCancellationToken));

        // Act
        var expired = await expiring.Worker.ExpireDueAsync(10, TestCancellationToken);

        // Assert
        Assert.Equal(0, expired);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExpireDueAsync_EarlierExpiryOfAnotherGeneration_ExpiresTheEligibleAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var generations = await ArrangeTwoExpiringGenerationsAsync(db);

        // Act
        var expired = await generations.Worker.ExpireDueAsync(1, TestCancellationToken);

        // Assert
        Assert.Equal(1, expired);
        var current = await generations.Admin.InspectAsync(Hr, "app", generations.CurrentUser, TestCancellationToken);
        var old = await generations.OldAdmin.InspectAsync(Hr, "app", generations.OldUser, TestCancellationToken);
        Assert.NotNull(current);
        Assert.NotNull(old);
        Assert.Null(current.LocalStatusOverride);
        Assert.True(old.LocalStatusOverride);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExpireDueAsync_OnlyTheOverrideOfAnotherGenerationLeft_ExpiresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var generations = await ArrangeTwoExpiringGenerationsAsync(db);
        RequireOutcome(1, await generations.Worker.ExpireDueAsync(1, TestCancellationToken));

        // Act
        var expired = await generations.Worker.ExpireDueAsync(1, TestCancellationToken);

        // Assert
        Assert.Equal(0, expired);
    }

    private static async Task<ExpiringOverride> ArrangeExpiringOverrideAsync(
        Db db,
        ScimProvisioningScope? source = null
    )
    {
        var scope = source ?? Hr;
        var clock = new StepClock();
        var host = new Host { Automatic = true };
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            host,
            clock);

        var store = CreateStore(db, mapping);
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        var user = (await store.CreateUserAsync(scope, new ScimUserCreate("one", Active: false), TestCancellationToken))
            .Id;

        var state = await admin.InspectAsync(scope, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        await admin.SetStatusOverrideAsync(
            scope,
            "app",
            Account,
            true,
            state.TargetRevision ?? throw new InvalidOperationException("The link has no target revision."),
            clock
                .GetUtcNow()
                .AddSeconds(30),
            TestCancellationToken);

        return new ExpiringOverride(
            clock,
            store,
            new ScimAccountOverrideMaintenance<Db>(store, mapping, clock),
            user,
            host);
    }

    private static async Task<ExpiringGenerations> ArrangeTwoExpiringGenerationsAsync(
        Db db
    )
    {
        var clock = new StepClock();
        var old = await CreateOverriddenAccountAsync(db, clock, 1, 10);
        var current = await CreateOverriddenAccountAsync(db, clock, 2, 20);
        clock.Utc = clock.Utc.AddMinutes(1);
        var store = CreateStore(db, current.Mapping);

        return new ExpiringGenerations(
            new ScimAccountOverrideMaintenance<Db>(store, current.Mapping, clock),
            new ScimAccountAdministration<Db>(store, [current.Mapping]),
            new ScimAccountAdministration<Db>(store, [old.Mapping]),
            old.User,
            current.User);
    }

    private static async Task<(ScimAccountMapping<Db> Mapping, string User)> CreateOverriddenAccountAsync(
        Db db,
        StepClock clock,
        long generation,
        int seconds
    )
    {
        var name = FormattableString.Invariant($"generation-{generation}");
        var host = new Host
        {
            Automatic = true,
            Identity = new ScimAccountIdentity(name, "incarnation"),
        };

        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", generation, "hr", []) { LinkedTenants = ["partner"] },
            host,
            clock);

        var store = CreateStore(db, mapping);
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate(name, Active: false), TestCancellationToken)).Id;

        var link = await admin.InspectAsync(Hr, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        await admin.SetStatusOverrideAsync(
            Hr,
            "app",
            host.Identity,
            true,
            link.TargetRevision ?? throw new InvalidOperationException("The link has no target revision."),
            clock
                .GetUtcNow()
                .AddSeconds(seconds),
            TestCancellationToken);

        return (mapping, user);
    }

    /// <summary>A user whose account is active by a local override that expires after thirty seconds.</summary>
    private sealed record ExpiringOverride(
        StepClock Clock,
        EfScimStore<Db> Store,
        ScimAccountOverrideMaintenance<Db> Worker,
        string User,
        Host Host
    );

    /// <summary>
    /// Two generations with an expiring override each; the worker belongs to the current generation, whose
    /// override expires later than the old one.
    /// </summary>
    private sealed record ExpiringGenerations(
        ScimAccountOverrideMaintenance<Db> Worker,
        ScimAccountAdministration<Db> Admin,
        ScimAccountAdministration<Db> OldAdmin,
        string OldUser,
        string CurrentUser
    );
}
