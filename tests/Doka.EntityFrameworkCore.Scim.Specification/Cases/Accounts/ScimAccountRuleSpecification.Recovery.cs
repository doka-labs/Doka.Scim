namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    private static ScimDeliveryOptions RedeliveringRepair => new()
    {
        AutomaticRepairMethod = ScimRepairMethod.Redeliver,
        RetiredPayloadRetention = TimeSpan.FromDays(1),
    };

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task AdvanceAsync_DetachedLink_RestoresItsRights(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var other = await ArrangeSharedRightAsync(line);
        await line.DetachAsync(Csv, other);
        await line.SettleAsync();

        // Act
        var progress = await line.ResumeAsync(Csv, other);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, progress.State);
        Assert.False((await line.InspectAsync(Csv, other)).Detached);
        Assert.Equal(["reader", "writer"], (await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_OneOfTwoDetachedLinks_LeavesTheOtherOneDetached(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var other = await ArrangeSharedRightAsync(line);
        await line.DetachAsync(Csv, other);
        var second = await line.CreateUserAsync(Hr, true, Bob);
        await line.DetachAsync(Hr, second);
        var before = await line.InspectAsync(Hr, second);

        // Act
        await line.ResumeAsync(Csv, other);

        // Assert
        Assert.Equal(before, await line.InspectAsync(Hr, second));
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ResumeBesideAPausedLink_KeepsThePause(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var other = await ArrangeSharedRightAsync(line);
        await line.DetachAsync(Csv, other);
        var paused = await line.CreateUserAsync(Hr, false, Bob);
        var before = await line.InspectAsync(Hr, paused);

        // Act
        await line.ResumeAsync(Csv, other);

        // Assert
        Assert.True(before.ContributionsPaused);
        Assert.Equal(before, await line.InspectAsync(Hr, paused));
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_LinkChangedAfterTheAcceptance_NamesTheDecisionRevisionAndAppliesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var target = await ArrangeDetachedAsync(line);
        var operation = await line.AcceptAsync(Hr, target);
        await line.LinkAsync(Hr, target.ObjectKey);
        await line.DetachAsync(Hr, target.ObjectKey);
        var applied = line.Host.Applied.Count;

        // Act
        var progress = await line.AdvanceAsync(Hr, operation, target);

        // Assert
        Assert.Equal(ScimResumeState.Blocked, progress.State);
        Assert.Equal("decision-revision", progress.Blocker);
        Assert.Equal(applied, line.Host.Applied.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_AccountChangedAfterTheAcceptance_NamesTheTargetRevisionAndAppliesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var target = await ArrangeDetachedAsync(line);
        var operation = await line.AcceptAsync(Hr, target);
        await line.OverrideStatusAsync(true);
        var applied = line.Host.Applied.Count;

        // Act
        var progress = await line.AdvanceAsync(Hr, operation, target);

        // Assert
        Assert.Equal(ScimResumeState.Blocked, progress.State);
        Assert.Equal("target-revision", progress.Blocker);
        Assert.Equal(applied, line.Host.Applied.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_GenerationReplacedAfterTheAcceptance_NamesTheConfigurationAndAppliesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, true);
        await line.RegisterAsync(Policy(generation: 2));
        var preview = await line.Admin.PreviewAsync(Hr, "app", AccountLine.Identity(Alice), TestCancellationToken);
        var target = ScimAccountRecoveryTargets.Reconcile("app", preview);
        var operation = await line.AcceptAsync(Hr, target);
        await line.RegisterAsync(Policy(generation: 3));
        var applied = line.Host.Applied.Count;

        // Act
        var progress = await line.AdvanceAsync(Hr, operation, target);

        // Assert
        Assert.Equal(ScimResumeState.Blocked, progress.State);
        Assert.Equal("configuration", progress.Blocker);
        Assert.Equal(applied, line.Host.Applied.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_MembershipAndActiveRemovedWhileDetached_RestoresNoOldRightAndTakesTheLocalStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var group = await line.CreateGroupAsync(Hr, "readers");
        await line.RegisterAsync(Policy(rights: Right(Hr, group, "reader")));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetMembersAsync(Hr, group, "readers", user);
        await line.DetachAsync(Hr, user);
        await line.SetMembersAsync(Hr, group, "readers");
        await line.SetActiveAsync(Hr, user, null);
        await line.ChangeLocallyAsync(account => account.Administrative = false);

        // Act
        await line.ResumeAsync(Hr, user);

        // Assert
        var account = await line.ReadAsync();
        Assert.Empty(account.Rights);
        Assert.False(account.Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairOfABlockedDeactivationUnderANameOverride_KeepsTheOverrideAndClears(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile(), RedeliveringRepair);
        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.OverrideFieldAsync(NameOverride("manual"));
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, false, "second");
        line.Receiver.NextOutcome = ScimTargetOutcome.Permanent;
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Act
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        var account = await line.ReadUnsettledAsync();
        Assert.False(account.Effective);
        Assert.Equal("manual", account.Name);
        Assert.Equal([ScimIncidentStage.Opened, ScimIncidentStage.Cleared], line.Incidents.Stages);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairOfABlockedDeactivationUnderAStatusOverride_KeepsTheOverrideAndClears(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile(), RedeliveringRepair);
        var user = await line.CreateUserAsync(Hr, true);
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, false);
        await line.OverrideStatusAsync(true);
        line.Receiver.NextOutcome = ScimTargetOutcome.Permanent;
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Act
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.True((await line.ReadUnsettledAsync()).Effective);
        Assert.Equal([ScimIncidentStage.Opened, ScimIncidentStage.Cleared], line.Incidents.Stages);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairOfABlockedRevocationOfALockedAccount_KeepsTheLock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        var other = await ArrangeSharedRightAsync(line, options: RedeliveringRepair);
        await line.ChangeLocallyAsync(account => account.SecurityLocked = true);
        await line.ReconcileAsync();
        await line.SettleAsync();
        await line.DetachAsync(Csv, other);
        line.Receiver.NextOutcome = ScimTargetOutcome.Permanent;
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Act
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        var account = await line.ReadUnsettledAsync();
        Assert.False(account.Effective);
        Assert.Equal(["reader"], account.Rights);
        Assert.Equal([ScimIncidentStage.Opened, ScimIncidentStage.Cleared], line.Incidents.Stages);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairAfterTheDetachOfABlockedNameChange_KeepsTheNameOfTheApplication(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile(), RedeliveringRepair);
        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, false, "second");
        await line.DetachAsync(Hr, user);
        await line.ChangeLocallyAsync(account => account.Name = "application");
        line.Receiver.NextOutcome = ScimTargetOutcome.Permanent;
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Act
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal("application", (await line.ReadUnsettledAsync()).Name);
    }

    /// <summary>Links a user, detaches the link and returns the target of its resumption.</summary>
    private static async Task<ScimResumeTarget> ArrangeDetachedAsync(
        AccountLine line
    )
    {
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);
        await line.DetachAsync(Hr, user);

        return await line.ResumptionAsync(Hr, user);
    }
}
