using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines(null, false, true, true)]
    [DatabaseLines(false, false, false, false)]
    [DatabaseLines(null, true, true, false)]
    public async Task UserAsync_NewAccountStartsActiveByRule_YieldsToTheSourceValueAndTheLock(
        int databaseLevel,
        int efLevel,
        bool? supplied,
        bool locked,
        bool desired,
        bool effective
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Host.Created.Add("main");
        await LockAsync(lab, locked);
        var run = await lab.OpenAsync(Changed(1, "new-account"));

        // Act
        var user = await run.UserAsync(Hr, supplied);

        // Assert
        Assert.Equal(desired, (await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.Equal(effective, (await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_NewAccountUnderAnActivatingOverride_StaysDesiredInactive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Host.Created.Add("main");
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr);
        await run.OverrideAsync(true);

        // Act
        var state = await run.InspectAsync(Hr, user);

        // Assert
        Assert.Equal((false, true), (state.DesiredActive, state.LocalStatusOverride));
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines("write")]
    [DatabaseLines("second-link")]
    [DatabaseLines("generation")]
    [DatabaseLines("projection")]
    public async Task InspectAsync_LaterEventAfterTheAccountCreation_DoesNotRepeatTheInitialRule(
        int databaseLevel,
        int efLevel,
        string later
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Host.Created.Add("main");
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr);
        await first.StatusAsync(Hr, user, true);
        await first.StatusAsync(Hr, user, null);
        var second = await lab.OpenAsync(Policy(2));
        Task work = later switch
        {
            "write" => first.StatusAsync(Hr, user, null),
            "second-link" => first.UserAsync(Csv),
            "generation" => second.ReconcileAsync(),
            _ => first.OverrideAsync(null),
        };

        await work;

        // Act
        var state = await second.InspectAsync(Hr, user);

        // Assert
        Assert.Equal((ScimAccountStatusOrigin.Retained, true), (state.DesiredOrigin, state.DesiredActive));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReconcileAsync_InitialRuleTurnedOnForAnExistingAccount_KeepsItsStatus(
        int databaseLevel,
        int efLevel,
        bool active
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.EditAsync(async db => (await db.Accounts.SingleAsync(TestCancellationToken)).Administrative = active);

        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr);
        var second = await lab.OpenAsync(Changed(2, "new-account"));

        // Act
        await second.ReconcileAsync();

        // Assert
        var state = await second.InspectAsync(Hr, user);
        Assert.Equal((ScimAccountStatusOrigin.ExistingAccount, active), (state.DesiredOrigin, state.DesiredActive));
        Assert.Equal(1, state.DesiredGeneration);
        Assert.Equal(active, (await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_AccountThatNeverHadALeader_StaysActive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1));
        await first.UserAsync(Csv, true);
        var second = await lab.OpenAsync(Policy(2));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(false, ScimAccountStatusOrigin.LostLeader, false)]
    [DatabaseLines(null, ScimAccountStatusOrigin.RetainedAfterLostLeader, true)]
    public async Task ReconcileAsync_LeaderEndedUnderTheEarlierGeneration_AppliesTheCurrentRule(
        int databaseLevel,
        int efLevel,
        bool? rule,
        ScimAccountStatusOrigin origin,
        bool desired
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(LostLeader(null));
        var leader = await first.UserAsync(Hr, true);
        var remaining = await first.UserAsync(Csv, true);
        await first.DetachAsync(Hr, leader);
        var second = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 2, "hr", [])
            {
                LinkedTenants = ["partner"],
                LostLeaderStatus = rule,
            });

        // Act
        await second.ReconcileAsync();

        // Assert
        var state = await second.InspectAsync(Csv, remaining);
        Assert.Equal((origin, desired), (state.DesiredOrigin, state.DesiredActive));
    }

    [Theory]
    [DatabaseLines(null, true, true, true)]
    [DatabaseLines(null, false, false, false)]
    [DatabaseLines(false, true, false, false)]
    [DatabaseLines(true, false, true, true)]
    public async Task UserAsync_RuleForExistingAccounts_ReplacesOnlyAMissingActive(
        int databaseLevel,
        int efLevel,
        bool? supplied,
        bool rule,
        bool desired,
        bool effective
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Existing(rule));

        // Act
        var user = await run.UserAsync(Hr, supplied);

        // Assert
        Assert.Equal(desired, (await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.Equal(effective, (await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_RuleForExistingAccountsAndANonLeadingLink_ChangesNoStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Existing(false));
        var leader = await run.UserAsync(Hr, true);

        // Act
        await run.UserAsync(Csv);

        // Assert
        Assert.True((await run.InspectAsync(Hr, leader)).DesiredActive);
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_RuleForExistingAccountsAndALock_KeepsTheAccountIneffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await LockAsync(lab);
        var run = await lab.OpenAsync(Existing(true));

        // Act
        var user = await run.UserAsync(Hr);

        // Assert
        Assert.True((await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_LockedExistingAccountWithoutActive_StaysIneffectiveAndUnset(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await LockAsync(lab);
        var run = await lab.OpenAsync(Policy(1));

        // Act
        var user = await run.UserAsync(Hr);

        // Assert
        Assert.True((await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.False((await lab.StateAsync()).Effective);
        var stored = await run.Store.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken);
        Assert.NotNull(stored);
        Assert.False(stored.Resource.TryGetProperty("active", out _));
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task DeliverAsync_LinkOfAnExistingAccountWithoutActive_KeepsItActive(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var run = await lab.OpenAsync(Policy(1));
        await run.UserAsync(Hr);

        // Act
        await run.DeliverAsync();

        // Assert
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, true)]
    public async Task StatusAsync_ExplicitValueAfterTheRuleForARemovedActive_WinsAgain(
        int databaseLevel,
        int efLevel,
        bool rule,
        bool later
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(RemovedActive(rule));
        var user = await run.UserAsync(Hr, !rule);
        await run.StatusAsync(Hr, user, null);
        var afterRemoval = await lab.StateAsync();

        // Act
        await run.StatusAsync(Hr, user, later);

        // Assert
        Assert.Equal(rule, afterRemoval.Effective);
        Assert.Equal(later, (await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task StatusAsync_ActiveRemovedAfterADeactivation_StaysInactive(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.DeliverAsync();
        await run.StatusAsync(Hr, user, false);

        // Act
        await run.StatusAsync(Hr, user, null);
        await run.DeliverAsync();

        // Assert
        Assert.False((await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_ActivatingRuleForARemovedActiveUnderALock_StaysIneffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(RemovedActive(true));
        var user = await run.UserAsync(Hr, false);
        await LockAsync(lab);

        // Act
        await run.StatusAsync(Hr, user, null);

        // Assert
        Assert.True((await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.False((await lab.StateAsync()).Effective);
    }

    private static ScimAccountPolicy Existing(
        bool rule
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        ExistingAccountActive = rule,
    };
}
