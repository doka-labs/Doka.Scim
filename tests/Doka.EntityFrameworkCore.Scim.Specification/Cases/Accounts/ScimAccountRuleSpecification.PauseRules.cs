using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MembershipsChangedDuringARetainedPause_StoresThemWithoutARight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var first = await line.CreateGroupAsync(Hr, "readers");
        var second = await line.CreateGroupAsync(Hr, "writers");
        await line.RegisterAsync(PauseRule(true, Right(Hr, first, "reader"), Right(Hr, second, "writer")));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetMembersAsync(Hr, first, "readers", user);
        await line.SetActiveAsync(Hr, user, false);
        await line.SetActiveAsync(Hr, user, null);
        await line.SetMembersAsync(Hr, second, "writers", user);

        // Act
        await line.SetMembersAsync(Hr, first, "readers");

        // Assert
        Assert.Equal(["writer"], await line.ContributionsAsync());
        Assert.Empty((await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ReactivatedAfterMembershipChangesDuringThePause_GrantsOnlyTheCurrentRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var first = await line.CreateGroupAsync(Hr, "readers");
        var second = await line.CreateGroupAsync(Hr, "writers");
        await line.RegisterAsync(PauseRule(true, Right(Hr, first, "reader"), Right(Hr, second, "writer")));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetMembersAsync(Hr, first, "readers", user);
        await line.SetActiveAsync(Hr, user, false);
        await line.SetMembersAsync(Hr, second, "writers", user);
        await line.SetMembersAsync(Hr, first, "readers");

        // Act
        await line.SetActiveAsync(Hr, user, true);

        // Assert
        Assert.Equal(["writer"], (await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ActiveRemovedUnderARuleThatEndsThePause_RestoresTheRightOfALockedAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var user = await ArrangeReaderAsync(line, retain: false);
        await line.SetActiveAsync(Hr, user, false);
        await line.ChangeLocallyAsync(account => account.SecurityLocked = true);
        await line.OverrideStatusAsync(true);

        // Act
        await line.SetActiveAsync(Hr, user, null);

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["reader"], account.Rights);
        Assert.False(account.Effective);
        Assert.False((await line.InspectAsync(Hr, user)).ContributionsPaused);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_PauseReplayedAfterItsEnd_KeepsTheRestoredRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        var user = await ArrangeReaderAsync(line, retain: false);
        await line.SetActiveAsync(Hr, user, false);
        await line.SettleAsync();
        var pause = line.Receiver.Delivered.Count - 1;
        await line.SetActiveAsync(Hr, user, null);
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(pause);

        // Assert
        Assert.Equal(["reader"], (await line.ReadUnsettledAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_PauseStillWaitingWhenActiveIsRemoved_WithdrawsTheRightAfterARestart(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        var user = await ArrangeReaderAsync(line);
        await line.SetActiveAsync(Hr, user, false);
        await line.SetActiveAsync(Hr, user, null);
        await line.PurgeHistoryAsync();
        await line.RestartAsync();

        // Act
        await line.SettleAsync();

        // Assert
        Assert.Empty((await line.ReadUnsettledAsync()).Rights);
        Assert.True((await line.InspectAsync(Hr, user)).ContributionsPaused);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReplaceAsync_ActiveRemovedAfterAPause_KeepsThePauseAcrossARestart(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var user = await ArrangeReaderAsync(line);
        await line.SetActiveAsync(Hr, user, false);

        // Act
        await line.SetActiveAsync(Hr, user, null);

        // Assert
        await line.SettleAsync();
        await line.PurgeHistoryAsync();
        await line.RestartAsync();
        Assert.True((await line.InspectAsync(Hr, user)).ContributionsPaused);
        Assert.Empty((await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ActiveRemovedAfterThePauseEnded_KeepsTheRights(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var user = await ArrangeReaderAsync(line);
        await line.SetActiveAsync(Hr, user, false);
        await line.SetActiveAsync(Hr, user, true);

        // Act
        await line.SetActiveAsync(Hr, user, null);

        // Assert
        Assert.Equal(["reader"], (await line.ReadAsync()).Rights);
        Assert.False((await line.InspectAsync(Hr, user)).ContributionsPaused);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ActiveRemovedAfterTrue_KeepsTheRights(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var user = await ArrangeReaderAsync(line);

        // Act
        await line.SetActiveAsync(Hr, user, null);

        // Assert
        Assert.Equal(["reader"], (await line.ReadAsync()).Rights);
        Assert.False((await line.InspectAsync(Hr, user)).ContributionsPaused);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReplaceAsync_UserWithoutActivePaused_SeparatesThePauseFromTheStatus(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var group = await line.CreateGroupAsync(Csv, "readers");
        await line.RegisterAsync(Policy(rights: Right(Csv, group, "reader")));
        await line.CreateUserAsync(Hr, true);
        var user = await line.CreateUserAsync(Csv, null);
        await line.SetMembersAsync(Csv, group, "readers", user);

        // Act
        await line.SetActiveAsync(Csv, user, false);

        // Assert
        var link = await line.InspectAsync(Csv, user);
        var account = await line.ReadAsync();
        Assert.True(link.ContributionsPaused);
        Assert.True(link.DesiredActive);
        Assert.Empty(account.Rights);
        Assert.True(account.Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_GrantReplayedAfterThePause_GrantsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        var group = await line.CreateGroupAsync(Hr, "readers");
        await line.RegisterAsync(Policy(rights: Right(Hr, group, "reader")));
        var user = await line.CreateUserAsync(Hr, null);
        await line.SetMembersAsync(Hr, group, "readers", user);
        await line.SetActiveAsync(Hr, user, false);
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(1);

        // Assert
        var account = await line.ReadUnsettledAsync();
        Assert.Empty(account.Rights);
        Assert.False(account.Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_GrantStillWaitingAtThePause_EndsWithoutTheRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        var group = await line.CreateGroupAsync(Hr, "readers");
        await line.RegisterAsync(Policy(rights: Right(Hr, group, "reader")));
        var user = await line.CreateUserAsync(Hr, null);
        await line.SetMembersAsync(Hr, group, "readers", user);
        await line.SetActiveAsync(Hr, user, false);

        // Act
        await line.SettleAsync();

        // Assert
        Assert.Equal(3, line.Receiver.Delivered.Count);
        Assert.Empty((await line.ReadUnsettledAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_LinkEffectWithoutActiveStillWaiting_ShowsTheKeptStatusAsUnconfirmed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());

        // Act
        var user = await line.CreateUserAsync(Hr, null);

        // Assert
        var link = await line.InspectAsync(Hr, user);
        Assert.Null(link.SourceActive);
        Assert.True(link.DesiredActive);
        Assert.Equal(1, await line.CountWaitingAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_ExplicitStatusDelivered_ShowsItAsConfirmed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, null);
        await line.SetActiveAsync(Hr, user, false);

        // Act
        await line.SettleAsync();

        // Assert
        var link = await line.InspectAsync(Hr, user);
        Assert.False(link.SourceActive);
        Assert.False(link.DesiredActive);
        Assert.Equal(0, await line.CountWaitingAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_LinkEffectWithoutActiveReplayedAfterADeactivation_KeepsTheAccountInactive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, null);
        await line.SetActiveAsync(Hr, user, false);
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(0);

        // Assert
        Assert.False((await line.ReadUnsettledAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ActiveRemovedBeforeTheDeactivationArrived_EndsInactive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, false);
        await line.SetActiveAsync(Hr, user, null);

        // Act
        await line.SettleAsync();

        // Assert
        Assert.False((await line.ReadUnsettledAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_ActivationReplayedAfterActiveWasRemoved_KeepsTheAccountInactive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetActiveAsync(Hr, user, false);
        await line.SetActiveAsync(Hr, user, null);
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(0);

        // Assert
        Assert.False((await line.ReadUnsettledAsync()).Effective);
    }

    private static ScimAccountPolicy PauseRule(
        bool retain,
        params ScimGroupRight[] rights
    ) => new("tenant", "app", 1, "hr", rights)
    {
        LinkedTenants = ["partner"],
        RetainPauseWhenMissing = retain,
    };

    /// <summary>Links an active HR user whose group grants the reader right, and delivers both effects.</summary>
    private static async Task<string> ArrangeReaderAsync(
        AccountLine line,
        bool retain = true
    )
    {
        var group = await line.CreateGroupAsync(Hr, "readers");
        await line.RegisterAsync(PauseRule(retain, Right(Hr, group, "reader")));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetMembersAsync(Hr, group, "readers", user);
        await line.SettleAsync();

        return user;
    }
}
