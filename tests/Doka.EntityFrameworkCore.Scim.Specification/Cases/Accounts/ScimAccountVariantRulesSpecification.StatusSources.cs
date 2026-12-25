using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines("""{"op":"remove","path":"active"},{"op":"add","path":"active","value":false}""", false)]
    [DatabaseLines("""{"op":"replace","path":"active","value":false},{"op":"remove","path":"active"}""", true)]
    [DatabaseLines("""{"op":"replace","path":"displayName","value":"New"}""", true)]
    [DatabaseLines("""{"op":"remove","path":"active"}""", true)]
    public async Task PatchAsync_OperationsOnActive_ProjectOnlyTheResultingStatus(
        int databaseLevel,
        int efLevel,
        string operations,
        bool desired
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);

        // Act
        await run.PatchAsync(Hr, user, operations);

        // Assert
        Assert.Equal(desired, (await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.All(lab.Host.Applied.Skip(1), item => Assert.Equal(desired, item.EffectiveActive));
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_LeaderWithoutActiveJoinsAManagedAccount_KeepsTheDesiredStatusNotTheTargetOne(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, "hr", [])
            {
                LinkedTenants = ["partner"],
                LostLeaderStatus = null,
            });

        var user = await run.UserAsync(Hr, false);
        await run.UserAsync(Csv, true);
        await run.DetachAsync(Hr, user);
        await run.StatusAsync(Hr, user, null);
        await lab.EditAsync(async db => (await db.Accounts.SingleAsync(TestCancellationToken)).Administrative = true);

        // Act
        await run.LinkAsync(Hr, user);

        // Assert
        Assert.False((await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task LinkAsync_SecondLeader_KeepsTheStatusAndTheFirstLeader(
        int databaseLevel,
        int efLevel,
        bool sameSourceName
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var leader = await run.UserAsync(Hr, true);
        lab.Host.Resolves = null;
        var scope = sameSourceName
            ? PartnerHr
            : Hr;

        var second = await run.UserAsync(scope, false, "two");

        // Act
        var error = await Record.ExceptionAsync(() => run.LinkAsync(scope, second));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var fresh = await lab.OpenAsync(Policy(1));
        var state = await fresh.InspectAsync(Hr, leader);
        Assert.Equal((true, false), (state.DesiredActive, state.Detached));
        Assert.Null((await fresh.InspectAsync(scope, second)).Account);
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines("tenant", true)]
    [DatabaseLines("partner", false)]
    public async Task UserAsync_TwoTenantsWithTheLeadingSourceName_FollowsTheConfiguredTenant(
        int databaseLevel,
        int efLevel,
        string leadingTenant,
        bool effective
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, "hr", [])
            {
                LinkedTenants = ["partner"],
                LeadingTenant = leadingTenant,
            });

        await run.UserAsync(Hr, true);

        // Act
        await run.UserAsync(PartnerHr, false);

        // Assert
        Assert.Equal(effective, (await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(true, true, false, true)]
    [DatabaseLines(true, false, false, false)]
    [DatabaseLines(true, true, true, false)]
    public async Task StatusAsync_AggregatedStatusOfTwoTenants_FollowsTheRuleBelowTheLock(
        int databaseLevel,
        int efLevel,
        bool home,
        bool partner,
        bool locked,
        bool effective
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await LockAsync(lab, locked);
        var run = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, null, [])
            {
                LinkedTenants = ["partner"],
                AggregateStatus = (sources, _) => sources.All(source => source.Active == true),
            });

        var first = await run.UserAsync(Hr, home);
        var second = await run.UserAsync(Csv);

        // Act
        await run.StatusAsync(Csv, second, partner);

        // Assert
        var state = await run.InspectAsync(Hr, first);
        Assert.Equal((ScimAccountStatusOrigin.Aggregated, home && partner), (state.DesiredOrigin, state.DesiredActive));
        Assert.Equal(effective, (await lab.StateAsync()).Effective);
        Assert.Equal(home, state.SourceActive);
    }

    [Theory]
    [DatabaseLines(null, false)]
    [DatabaseLines(null, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task EndAsync_LeaderOfALockedAccount_LeavesItIneffective(
        int databaseLevel,
        int efLevel,
        bool? rule,
        bool detached
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(LostLeader(rule));
        var leader = await run.UserAsync(Hr, true);
        await LockAsync(lab);

        // Act
        await EndAsync(run, leader, detached);

        // Assert
        Assert.Equal((true, false), (lab.Host.Applied[^1].DesiredActive, lab.Host.Applied[^1].EffectiveActive));
        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task OverrideAsync_InactiveOverrideOfAnActiveLeader_StopsTheAccountUntilItsRelease(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.OverrideAsync(false);
        var overridden = (await lab.StateAsync()).Effective;
        var desired = (await run.InspectAsync(Hr, user)).DesiredActive;

        // Act
        await run.OverrideAsync(null);

        // Assert
        Assert.False(overridden);
        Assert.True(desired);
        Assert.True((await lab.StateAsync()).Effective);
    }
}
