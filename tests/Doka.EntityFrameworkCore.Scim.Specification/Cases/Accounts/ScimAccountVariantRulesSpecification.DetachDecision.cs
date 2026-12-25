using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_BoundLink_RecordsWhoEndedItAndWhen(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        lab.Clock.Now += TimeSpan.FromHours(2);

        // Act
        await run.Admin.DetachAsync(
            new ScimProvisioningScope("tenant", "hr", "operator"),
            "app",
            user,
            1,
            TestCancellationToken);

        // Assert
        var link = await LinkRowAsync(lab, user);
        var recorded = await lab.ReadAsync(db => db
            .Set<ScimAccountEvent>()
            .SingleAsync(row => row.Reason == "detach", TestCancellationToken));

        Assert.Equal(("operator", recorded.OperationId), (link.LastActor, link.LastOperation));
        Assert.Equal(lab.Clock.Now.UtcTicks, recorded.UtcTicks);
        Assert.Equal(lab.Clock.Now, (await run.InspectAsync(Hr, user)).Ended);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_UserWithoutAnAccount_RecordsTheTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Host.Resolves = null;
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        lab.Clock.Now += TimeSpan.FromHours(2);

        // Act
        await run.DetachAsync(Hr, user);

        // Assert
        Assert.Equal(lab.Clock.Now, (await run.InspectAsync(Hr, user)).Ended);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_DetachDecisionAfterAJournalErasure_SurvivesARestart(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.DetachAsync(Hr, user);
        await EraseJournalAsync(lab, run, user);
        var restarted = await lab.OpenAsync(Policy(1));

        // Act
        await restarted.StatusAsync(Hr, user, false);

        // Assert
        Assert.True((await restarted.InspectAsync(Hr, user)).Detached);
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_ReleaseOfADetachDecision_KeepsTheUserRevisionAndClearsTheTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.DetachAsync(Hr, user);

        // Act
        await run.LinkAsync(Hr, user);

        // Assert
        var stored = await run.Store.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(1, stored.Revision);
        Assert.Null((await run.InspectAsync(Hr, user)).Ended);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    public async Task LinkAsync_OverrideAndMarkerSetWhileDetached_KeepsBoth(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.DetachAsync(Hr, user);
        await run.OverrideAsync(false);
        await lab.EditAsync(async db => (await db.Accounts.SingleAsync(TestCancellationToken)).Marker = true);

        // Act
        await run.LinkAsync(Hr, user);

        // Assert
        var state = await run.InspectAsync(Hr, user);
        Assert.Equal((false, false, true), (state.Detached, state.LocalStatusOverride, state.DesiredActive));
        Assert.Equal(new ScimLabState(false, true, ""), await lab.StateAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountDetachMarker.Preserve, 1, false)]
    [DatabaseLines(ScimAccountDetachMarker.OnDetach, 1, true)]
    [DatabaseLines(ScimAccountDetachMarker.OnFinalDetach, 1, false)]
    [DatabaseLines(ScimAccountDetachMarker.Preserve, 2, false)]
    [DatabaseLines(ScimAccountDetachMarker.OnDetach, 2, true)]
    [DatabaseLines(ScimAccountDetachMarker.OnFinalDetach, 2, true)]
    public async Task DetachAsync_MarkerRule_MarksTheAccountWithoutAJournalEntry(
        int databaseLevel,
        int efLevel,
        ScimAccountDetachMarker rule,
        int detached,
        bool marker
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Marking(rule));
        var user = await run.UserAsync(Hr, true);
        var partner = await run.UserAsync(Csv, true);

        // Act
        await run.DetachAsync(Hr, user);
        if (detached == 2)
        {
            await run.DetachAsync(Csv, partner);
        }

        // Assert
        Assert.Equal(marker, (await lab.StateAsync()).Marker);
        Assert.Equal(
            2,
            await lab.ReadAsync(db => db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken)));
    }

    [Theory]
    [DatabaseLines(ScimAccountDetachMarker.Preserve)]
    [DatabaseLines(ScimAccountDetachMarker.OnFinalDetach)]
    public async Task DetachAsync_AccountThatCarriesAMarker_KeepsItThroughDetachAndRelink(
        int databaseLevel,
        int efLevel,
        ScimAccountDetachMarker rule
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.EditAsync(async db => (await db.Accounts.SingleAsync(TestCancellationToken)).Marker = true);
        var run = await lab.OpenAsync(Marking(rule));
        var user = await run.UserAsync(Hr, true);
        await run.DetachAsync(Hr, user);

        // Act
        await run.LinkAsync(Hr, user);

        // Assert
        Assert.True((await lab.StateAsync()).Marker);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_BoundLink_HandsTheHostItsContextWithoutADeletionOrigin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(4));
        var user = await run.UserAsync(Hr, true);
        lab.Clock.Now += TimeSpan.FromHours(2);

        // Act
        var revision = await run.DetachAsync(Hr, user);

        // Assert
        var projection = lab.Host.Applied[^1];
        Assert.Equal(("detach", 4L, lab.Clock.Now), (projection.Cause, projection.Generation, projection.Changed));
        Assert.Equal((2L, 1L), (projection.TargetRevision, projection.PreviousRevision));
        Assert.Equal(
            revision,
            Assert.Single(projection.LinkVersions)
                .Revision);

        Assert.Equal((await LinkRowAsync(lab, user)).LastOperation, projection.OperationId);
        Assert.Null(projection.DeletionOrigin);
        Assert.Equal(0, projection.RemainingLinks);
    }

    private static Task<ScimAccountLink> LinkRowAsync(
        ScimAccountLab lab,
        string user
    ) => lab.ReadAsync(db => db
        .Set<ScimAccountLink>()
        .SingleAsync(row => row.UserId == user, TestCancellationToken));

    private static ScimAccountPolicy Marking(
        ScimAccountDetachMarker rule
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        DetachMarker = rule,
    };
}
