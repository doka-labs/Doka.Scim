using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines(null, false, ScimAccountStatusOrigin.ExistingAccount, true)]
    [DatabaseLines(null, true, ScimAccountStatusOrigin.NewAccountRule, false)]
    [DatabaseLines(true, true, ScimAccountStatusOrigin.SourceValue, true)]
    [DatabaseLines(false, false, ScimAccountStatusOrigin.SourceValue, false)]
    public async Task InspectAsync_AfterTheFirstLink_NamesTheRuleBehindTheStatus(
        int databaseLevel,
        int efLevel,
        bool? supplied,
        bool created,
        ScimAccountStatusOrigin origin,
        bool desired
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        if (created)
        {
            lab.Host.Created.Add("main");
        }

        var run = await lab.OpenAsync(Policy(3));
        var user = await run.UserAsync(Hr, supplied);

        // Act
        var state = await run.InspectAsync(Hr, user);

        // Assert
        Assert.Equal((origin, desired), (state.DesiredOrigin, state.DesiredActive));
        Assert.Equal((1L, 3L), (state.DesiredSourceRevision, state.DesiredGeneration));
        Assert.Equal(supplied, state.SourceActive);
    }

    [Theory]
    [DatabaseLines(false, false, ScimAccountStatusOrigin.LostLeader, false)]
    [DatabaseLines(false, true, ScimAccountStatusOrigin.LostLeader, false)]
    [DatabaseLines(null, false, ScimAccountStatusOrigin.RetainedAfterLostLeader, true)]
    [DatabaseLines(null, true, ScimAccountStatusOrigin.RetainedAfterLostLeader, true)]
    [DatabaseLines(true, false, ScimAccountStatusOrigin.LostLeader, true)]
    [DatabaseLines(true, true, ScimAccountStatusOrigin.LostLeader, true)]
    public async Task InspectAsync_RemainingLinkAfterTheLeaderEnded_NamesTheLostLeader(
        int databaseLevel,
        int efLevel,
        bool? rule,
        bool detached,
        ScimAccountStatusOrigin origin,
        bool desired
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(LostLeader(rule));
        var leader = await run.UserAsync(Hr, true);
        var remaining = await run.UserAsync(Csv, true);
        await EndAsync(run, leader, detached);

        // Act
        var state = await run.InspectAsync(Csv, remaining);

        // Assert
        Assert.Equal((origin, desired), (state.DesiredOrigin, state.DesiredActive));
        Assert.Equal(1, state.DesiredSourceRevision);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_RemainingLinkAfterTheLeaderSentInactive_NamesTheSourceValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var leader = await run.UserAsync(Hr, true);
        var remaining = await run.UserAsync(Csv, true);
        var changed = await run.StatusAsync(Hr, leader, false);

        // Act
        var state = await run.InspectAsync(Csv, remaining);

        // Assert
        Assert.Equal((ScimAccountStatusOrigin.SourceValue, false), (state.DesiredOrigin, state.DesiredActive));
        Assert.Equal(changed.Revision, state.DesiredSourceRevision);
    }

    [Theory]
    [DatabaseLines(null, ScimAccountStatusOrigin.Retained, true)]
    [DatabaseLines(false, ScimAccountStatusOrigin.RemovedActiveRule, false)]
    [DatabaseLines(true, ScimAccountStatusOrigin.RemovedActiveRule, true)]
    public async Task InspectAsync_AfterTheLeaderRemovedActive_NamesTheRuleAndTheRevision(
        int databaseLevel,
        int efLevel,
        bool? rule,
        ScimAccountStatusOrigin origin,
        bool desired
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(RemovedActive(rule));
        var user = await run.UserAsync(Hr, true);
        var removed = await run.StatusAsync(Hr, user, null);

        // Act
        var state = await run.InspectAsync(Hr, user);

        // Assert
        Assert.Equal((origin, desired), (state.DesiredOrigin, state.DesiredActive));
        Assert.Equal(removed.Revision, state.DesiredSourceRevision);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task InspectAsync_LinkedAccount_ReportsTheSecurityLock(
        int databaseLevel,
        int efLevel,
        bool locked
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await LockAsync(lab, locked);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);

        // Act
        var state = await run.InspectAsync(Hr, user);

        // Assert
        Assert.Equal(locked, state.SecurityLocked);
        Assert.True(state.DesiredActive);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_NewAccountWithoutActive_WritesTheInitialRuleToTheEventAndTheJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Host.Created.Add("main");
        var run = await lab.OpenAsync(Policy(1));

        // Act
        var user = await run.UserAsync(Hr);

        // Assert
        var recorded = await lab.ReadAsync(db => db
            .Set<ScimAccountEvent>()
            .SingleAsync(TestCancellationToken));

        Assert.Equal((ScimAccountStatusOrigin.NewAccountRule, false), (recorded.DesiredOrigin, recorded.Desired));
        var entry = await lab.ReadAsync(db => db
            .Set<ScimJournalEntry>()
            .SingleAsync(row => row.ResourceId == user, TestCancellationToken));

        Assert.Contains("\"StatusOrigin\":\"NewAccountRule\"", entry.MappingLinks, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_NewAccountWithoutActive_IsIneffectiveFromItsFirstCommit(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Host.Created.Add("main");
        var run = await lab.OpenAsync(Policy(1));

        // Act
        var user = await run.UserAsync(Hr);

        // Assert
        var projection = Assert.Single(lab.Host.Applied);
        Assert.False(projection.EffectiveActive);
        Assert.Equal(ScimAccountStatusOrigin.NewAccountRule, projection.DesiredOrigin);
        var stored = await run.Store.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken);
        Assert.NotNull(stored);
        Assert.False(stored.Resource.TryGetProperty("active", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_RetainedInactiveStatusAfterAJournalErasureAndARestart_KeepsItsOrigin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, false);
        await first.StatusAsync(Hr, user, null);
        await EraseJournalAsync(lab, first, user);
        var restarted = await lab.OpenAsync(Policy(1));
        await restarted.UserAsync(Csv, true);

        // Act
        var state = await restarted.InspectAsync(Hr, user);

        // Assert
        Assert.Equal((ScimAccountStatusOrigin.Retained, false), (state.DesiredOrigin, state.DesiredActive));
        Assert.False((await lab.StateAsync()).Effective);
    }

    private static async Task EndAsync(
        ScimAccountLabRun run,
        string user,
        bool detached
    )
    {
        if (detached)
        {
            await run.DetachAsync(Hr, user);

            return;
        }

        await run.DeleteAsync(Hr, user);
    }

    private static Task LockAsync(
        ScimAccountLab lab,
        bool locked = true
    ) => lab.EditAsync(async db
        => (await db.Accounts.SingleAsync(row => row.Key == "main", TestCancellationToken)).Locked = locked);

    /// <summary>Erases the complete resource journal of a User.</summary>
    private static async Task EraseJournalAsync(
        ScimAccountLab lab,
        ScimAccountLabRun run,
        string user
    )
    {
        var db = run.Services.GetRequiredService<ScimAccountLabDb>();
        var journal = new EfScimJournal<ScimAccountLabDb>(db, run.Store, new OpenJournalPolicy(), lab.Clock);
        if (await journal.EraseAsync(Hr, "User", user, 100, TestCancellationToken) == 0)
        {
            throw new InvalidOperationException("The journal held no entry of the user.");
        }
    }

    private static ScimAccountPolicy LostLeader(
        bool? rule,
        params ScimGroupRight[] rights
    ) => new("tenant", "app", 1, "hr", rights)
    {
        LinkedTenants = ["partner"],
        LostLeaderStatus = rule,
    };

    private static ScimAccountPolicy RemovedActive(
        bool? rule
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        RemovedActiveStatus = rule,
    };

    private sealed class OpenJournalPolicy : ScimJournalPolicy
    {
        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => true;
    }
}
