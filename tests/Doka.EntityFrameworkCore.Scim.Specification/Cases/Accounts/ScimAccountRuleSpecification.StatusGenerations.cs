using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_LeadMovedToTheOtherSource_TakesItsStatusUnderALock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await ArrangeTwoSourcesAsync(line, leaderActive: false);
        await line.ChangeLocallyAsync(account => account.SecurityLocked = true);
        await line.RegisterAsync(Policy(generation: 2, leader: "csv"));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task DetachAsync_FormerLeader_LeavesTheStatusOfTheNewLeader(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var (hr, _) = await ArrangeTwoSourcesAsync(line, leaderActive: false);
        await line.RegisterAsync(Policy(generation: 2, leader: "csv"));
        await line.ReconcileAsync();

        // Act
        await line.DetachAsync(Hr, hr);

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_ActivationOfTheFormerLeaderReplayed_KeepsTheStatusOfTheNewLeader(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        var (_, csv) = await ArrangeTwoSourcesAsync(line, leaderActive: true);
        await line.RegisterAsync(Policy(generation: 2, leader: "csv"));
        await line.ReconcileAsync();
        await line.SetActiveAsync(Csv, csv, false);
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(0);

        // Assert
        Assert.False((await line.ReadUnsettledAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_EffectOfTheEarlierGenerationStillWaiting_IsRefused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, false);
        await line.RegisterAsync(Policy(generation: 2, leader: "csv"));

        // Act
        var error = await Record.ExceptionAsync(() => line.ReconcileAsync());

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_EarlierWorkerDeliveredItsLastEffect_AppliesTheNewGeneration(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, false);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2, leader: null));

        // Act
        await line.ReconcileAsync();

        // Assert
        await line.SettleAsync();
        Assert.Equal(2, line.Receiver.Delivered[^1].Operation.Generation);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_NewGenerationAfterAnUnknownOutcome_ConfirmsOnlyWithTheProofOfTheTarget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);
        line.Receiver.NextOutcome = ScimTargetOutcome.Unknown;
        await line.Dispatcher.DispatchAsync(TestCancellationToken);
        line.Clock.Now += TimeSpan.FromSeconds(30);
        await line.RestartAsync();
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, false);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2));
        var preview = await line.Admin.PreviewAsync(Hr, "app", AccountLine.Identity(Alice), TestCancellationToken);
        var target = ScimAccountRecoveryTargets.Reconcile("app", preview);
        var operation = await line.AcceptAsync(Hr, target);

        // Act
        // WHY: The states before and after the delivery are the behavior: a stored decision alone is no completion.
        var stored = await line.AdvanceOnceAsync(Hr, operation, target);
        await line.SettleAsync();
        var proven = await line.AdvanceOnceAsync(Hr, operation, target);

        // Assert
        Assert.Equal(ScimResumeState.AwaitingProjection, stored.State);
        Assert.Equal(ScimResumeState.Confirmed, proven.State);
        Assert.False((await line.ReadUnsettledAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_StatusHandedOver_ChangesOnlyTheStatus(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var group = await line.CreateGroupAsync(Hr, "readers");
        await line.RegisterAsync(Policy(rights: Right(Hr, group, "reader")), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SetMembersAsync(Hr, group, "readers", user);
        await line.SettleAsync();
        await line.RegisterAsync(HandoverRule(2, Right(Hr, group, "reader")), NameProfile(generation: 2));

        // Act
        await line.ReconcileAsync();

        // Assert
        var account = await line.ReadAsync();
        Assert.False(account.Effective);
        Assert.Equal(["reader"], account.Rights);
        Assert.Equal("source", account.Name);
        Assert.False(account.Marker);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_StatusOfOneAccountHandedOver_LeavesTheOtherAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, true);
        await line.CreateUserAsync(Hr, true, Bob);
        await line.RegisterAsync(HandoverRule(2));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.True((await line.ReadAsync(Bob)).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_StatusTakenBackAfterLocalAndSourceChanges_TakesTheCurrentSourceStatus(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        line.Host.NewlyCreated = true;
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, false);
        await line.SettleAsync();
        await line.RegisterAsync(HandoverRule(2));
        await line.ReconcileAsync();
        await line.SettleAsync();
        await line.ChangeLocallyAsync(account =>
        {
            account.Administrative = false;
            account.Marker = true;
        });

        await line.SetActiveAsync(Hr, user, true);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 3));

        // Act
        await line.ReconcileAsync();

        // Assert
        var account = await line.ReadAsync();
        Assert.True(account.Effective);
        Assert.True(account.Marker);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_HandoverReplayedAfterTheStatusWasTakenBack_KeepsTheSourceStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, true);
        await line.SettleAsync();
        await line.RegisterAsync(HandoverRule(2));
        await line.ReconcileAsync();
        await line.SettleAsync();
        var handover = line.Receiver.Delivered.Count - 1;
        await line.RegisterAsync(Policy(generation: 3));
        await line.ReconcileAsync();
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(handover);

        // Assert
        Assert.True((await line.ReadUnsettledAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_LeadMovedAwayFromTheOnlySourceOfAnAccount_AppliesTheRuleForALostLeader(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, true);
        await line.RegisterAsync(Policy(generation: 2, leader: "csv"));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.False(await line.DesiredAsync());
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_LeadMovedToAnExistingAccountWithoutActive_KeepsItsStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Csv, null);
        line.Host.NewlyCreated = true;
        await line.RegisterAsync(Policy(generation: 2, leader: "csv"));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_StatusChangedAcrossGenerations_TakesTheCurrentLeader(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var (hr, _) = await ArrangeTwoSourcesAsync(line, leaderActive: true);
        await line.RegisterAsync(Policy(generation: 2, leader: "csv"));
        await line.ReconcileAsync();
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, hr, false);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 3));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.False(await line.DesiredAsync());
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_SourceStatusChangesAtTheSameTime_EndsWithTheSourceStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);
        await line.RegisterAsync(Policy(generation: 2));
        Func<EfScimStore<AppDb>, Task> write = store => ReplaceAsync(
            store,
            Hr,
            ScimIdentityResourceTypes.User,
            user,
            User("user", false));

        var other = line.StoreBesideTheNextEffect(write);

        // Act
        await line.WithRetryAsync(() => line.ReconcileAsync());
        await line.FinishBesideReconciliationAsync(other, write);

        // Assert
        Assert.False((await line.ReadAsync()).Effective);
    }

    /// <summary>Links one user of each source to one account that HR leads.</summary>
    private static async Task<(string Hr, string Csv)> ArrangeTwoSourcesAsync(
        AccountLine line,
        bool leaderActive
    )
    {
        await line.RegisterAsync(Policy());
        var hr = await line.CreateUserAsync(Hr, leaderActive);
        var csv = await line.CreateUserAsync(Csv, true);
        await line.SettleAsync();

        return (hr, csv);
    }

    private static ScimAccountPolicy HandoverRule(
        long generation,
        params ScimGroupRight[] rights
    ) => new("tenant", "app", generation, null, rights)
    {
        LinkedTenants = ["partner"],
        HandoverStatus = (_, _) => false,
    };
}
