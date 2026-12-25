using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext, "inactive", ScimAccountPauseReason.SourceInactive)]
    [DatabaseLines(ScimAccountVariant.SameContext, "removed", ScimAccountPauseReason.RetainedAfterRemoval)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, "removed", ScimAccountPauseReason.RetainedAfterRemoval)]
    [DatabaseLines(ScimAccountVariant.Durable, "removed", ScimAccountPauseReason.RetainedAfterRemoval)]
    [DatabaseLines(ScimAccountVariant.SameContext, "active", ScimAccountPauseReason.None)]
    public async Task InspectAsync_AfterAStatusChange_NamesThePauseAndItsRevision(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant,
        string step,
        ScimAccountPauseReason reason
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        var last = await run.StatusAsync(Hr, user, false);
        if (step != "inactive")
        {
            last = await run.StatusAsync(
                Hr,
                user,
                step == "active"
                    ? true
                    : null);
        }

        // Act
        var state = await run.InspectAsync(Hr, user);

        // Assert
        Assert.Equal(reason, state.PauseReason);
        Assert.Equal(last.Revision, state.SourceRevision);
        Assert.Equal(reason != ScimAccountPauseReason.None, state.ContributionsPaused);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_PauseOfTheMissingStatusRuleTurnedOff_RestoresTheContributions(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var first = await lab.OpenAsync(Pausing(1, group, includeWhenMissing: false));
        var user = await first.UserAsync(Hr);
        await first.MembersAsync(Hr, group, user);
        var paused = (await first.InspectAsync(Hr, user)).PauseReason;
        var before = (await lab.StateAsync()).Rights;
        var second = await lab.OpenAsync(Pausing(2, group));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal((ScimAccountPauseReason.MissingStatus, ""), (paused, before));
        Assert.Equal(ScimAccountPauseReason.None, (await second.InspectAsync(Hr, user)).PauseReason);
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_RetainedPauseUnderTheSameRuleChange_StaysPaused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var first = await lab.OpenAsync(Pausing(1, group, includeWhenMissing: false));
        var user = await first.UserAsync(Hr, false);
        await first.MembersAsync(Hr, group, user);
        await first.StatusAsync(Hr, user, null);
        var second = await lab.OpenAsync(Pausing(2, group));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal(ScimAccountPauseReason.RetainedAfterRemoval, (await second.InspectAsync(Hr, user)).PauseReason);
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_MissingStatusRuleTurnedOn_PausesOnlyThatSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await GrantLocallyAsync(lab, "local");
        await LockAsync(lab);
        var group = await lab.GroupAsync(Hr, "readers");
        var partner = await lab.GroupAsync(Csv, "partners");
        var first = await lab.OpenAsync(Pausing(1, group, partner: partner));
        await first.MembersAsync(Hr, group, await first.UserAsync(Hr));
        await first.MembersAsync(Csv, partner, await first.UserAsync(Csv, true));
        await first.OverrideAsync(true);
        var second = await lab.OpenAsync(Pausing(2, group, includeWhenMissing: false, partner: partner));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal(new ScimLabState(false, false, "writer"), await lab.StateAsync());
        Assert.Equal("local", await lab.LocalRightsAsync());
    }

    [Theory]
    [DatabaseLines("while-inactive", false, "reader")]
    [DatabaseLines("while-inactive", true, "")]
    [DatabaseLines("after-removal", false, "reader")]
    [DatabaseLines("after-removal", true, "")]
    [DatabaseLines("without-status", false, "")]
    [DatabaseLines("without-status", true, "reader")]
    public async Task StatusAsync_PauseOption_DecidesTheContributions(
        int databaseLevel,
        int efLevel,
        string option,
        bool value,
        string rights
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var run = await lab.OpenAsync(
            Pausing(
                1,
                group,
                includeWhenMissing: option != "without-status" || value,
                pauseWhenInactive: option != "while-inactive" || value,
                retainPause: option != "after-removal" || value));

        var user = await run.UserAsync(Hr, true);
        await run.MembersAsync(Hr, group, user);
        if (option == "after-removal")
        {
            await run.StatusAsync(Hr, user, false);
        }

        // Act
        await run.StatusAsync(
            Hr,
            user,
            option == "while-inactive"
                ? false
                : null);

        // Assert
        Assert.Equal(rights, (await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_PauseNotRetainedAfterRemoval_KeepsTheLeaderAndTheLock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var run = await lab.OpenAsync(Pausing(1, group, retainPause: false));
        var user = await run.UserAsync(Hr, false);
        await run.MembersAsync(Hr, group, user);
        await LockAsync(lab);

        // Act
        await run.StatusAsync(Hr, user, null);

        // Assert
        Assert.False((await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.Equal(new ScimLabState(false, false, "reader"), await lab.StateAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_ReactivatedAfterLeavingTheGroup_GrantsNoRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        await run.StatusAsync(Hr, user, false);
        await run.MembersAsync(Hr, group);

        // Act
        await run.StatusAsync(Hr, user, true);

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_ReactivatedAfterTheMappingWasWithdrawn_GrantsNoRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, user) = await ArrangeReaderAsync(lab);
        var first = await lab.OpenAsync(Policy(1, Reader(group)));
        await first.StatusAsync(Hr, user, false);
        var second = await lab.OpenAsync(Policy(2));
        await second.ReconcileAsync();

        // Act
        await second.StatusAsync(Hr, user, true);

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task MembersAsync_LeftAndJoinedAgainDuringARetainedPause_GrantsNoRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        await run.StatusAsync(Hr, user, false);
        await run.StatusAsync(Hr, user, null);
        await run.MembersAsync(Hr, group);

        // Act
        await run.MembersAsync(Hr, group, user);

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_InactiveOnlyWithinOneRequest_PausesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));

        // Act
        await run.PatchAsync(
            Hr,
            user,
            """{"op":"replace","path":"active","value":false},{"op":"remove","path":"active"}""");

        // Assert
        Assert.Equal(ScimAccountPauseReason.None, (await run.InspectAsync(Hr, user)).PauseReason);
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_RetainedPauseAfterAJournalErasureAndADetach_StaysPaused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        await run.StatusAsync(Hr, user, false);
        await run.StatusAsync(Hr, user, null);
        await EraseJournalAsync(lab, run, user);
        await run.DetachAsync(Hr, user);
        var restarted = await lab.OpenAsync(Policy(1, Reader(group)));

        // Act
        await restarted.LinkAsync(Hr, user);

        // Assert
        var state = await restarted.InspectAsync(Hr, user);
        Assert.Equal((ScimAccountPauseReason.RetainedAfterRemoval, false), (state.PauseReason, state.Detached));
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_ActiveRemovedAfterAnEndedPause_KeepsTheRights(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        await run.StatusAsync(Hr, user, false);
        await run.StatusAsync(Hr, user, true);

        // Act
        await run.StatusAsync(Hr, user, null);

        // Assert
        Assert.False((await run.InspectAsync(Hr, user)).ContributionsPaused);
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, true)]
    public async Task MembersAsync_SourceWithoutActiveBesideAnIneffectiveAccount_PreparesTheRightOnly(
        int databaseLevel,
        int efLevel,
        bool leaderActive,
        bool locked
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await LockAsync(lab, locked);
        var partner = await lab.GroupAsync(Csv, "partners");
        var run = await lab.OpenAsync(Policy(1, Partner(partner)));
        await run.UserAsync(Hr, leaderActive);

        // Act
        await run.MembersAsync(Csv, partner, await run.UserAsync(Csv));

        // Assert
        Assert.Equal(new ScimLabState(false, false, "reader"), await lab.StateAsync());
    }

    private static Task GrantLocallyAsync(
        ScimAccountLab lab,
        string right
    ) => lab.EditAsync(db =>
    {
        db.Grants.Add(
            new ScimLabGrant
            {
                Account = "main",
                Right = right,
                Local = true,
            });

        return Task.CompletedTask;
    });

    private static ScimAccountPolicy Pausing(
        long generation,
        string group,
        bool includeWhenMissing = true,
        bool pauseWhenInactive = true,
        bool retainPause = true,
        string? partner = null
    ) => new(
        "tenant",
        "app",
        generation,
        "hr",
        partner is null
            ? [Reader(group)]
            : [Reader(group), Partner(partner, "writer")])
    {
        LinkedTenants = ["partner"],
        IncludeWhenMissing = includeWhenMissing,
        PauseWhenInactive = pauseWhenInactive,
        RetainPauseWhenMissing = retainPause,
    };
}
