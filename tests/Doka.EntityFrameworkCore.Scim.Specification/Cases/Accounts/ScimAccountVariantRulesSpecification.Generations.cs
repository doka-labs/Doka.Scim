using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_OneOfTwoRulesForTheSameRightRemoved_KeepsTheRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await GrantLocallyAsync(lab, "reader");
        var group = await lab.GroupAsync(Hr, "readers");
        var first = await lab.OpenAsync(Policy(1, Reader(group), Reader(group, mapping: "second")));
        await first.MembersAsync(Hr, group, await first.UserAsync(Hr, true));
        var second = await lab.OpenAsync(Policy(2, Reader(group)));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
        Assert.Equal("reader", await lab.LocalRightsAsync());
        Assert.Equal(
            "read",
            Assert.Single(await ContributionsAsync(lab))
                .MappingId);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext, false, true)]
    [DatabaseLines(ScimAccountVariant.SameContext, true, false)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, false, true)]
    [DatabaseLines(ScimAccountVariant.Durable, false, true)]
    [DatabaseLines(ScimAccountVariant.Durable, true, false)]
    public async Task ReconcileAsync_RuleChangesItsReach_AppliesExactlyTheIndirectRight(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant,
        bool before,
        bool after
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var (parent, user) = await ArrangeNestedAsync(lab, before);
        var second = await lab.OpenAsync(Policy(2, Reader(parent, after)));
        var view = await SourceStateAsync(lab, second, parent, user);
        var preview = await second.Admin.PreviewAsync(Hr, "app", Main, TestCancellationToken);

        // Act
        await second.ReconcileAsync();
        await second.ActivateDeliveryAsync(1);
        await second.DeliverAsync();

        // Assert
        Assert.Equal(
            after
                ? "reader"
                : "",
            (await lab.StateAsync()).Rights);

        Assert.Equal(
            after
                ? ["reader"]
                : [],
            preview.AddedRights);

        Assert.Equal(
            before
                ? ["reader"]
                : [],
            preview.RemovedRights);

        Assert.Equal(view, await SourceStateAsync(lab, second, parent, user));
    }

    [Theory]
    [DatabaseLines]
    public async Task MembersAsync_ReachOfARuleChangedUnderTheSameGeneration_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (parent, _) = await ArrangeNestedAsync(lab, false);
        var changed = await lab.OpenAsync(Policy(1, Reader(parent, true)));

        // Act
        var error = await Record.ExceptionAsync(() => changed.MembersAsync(Hr, parent));

        // Assert
        Assert.Equal(
            ChangedRules,
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_NewRuleForAPausedSource_GrantsTheRightOnlyAfterTheReactivation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, false);
        await first.MembersAsync(Hr, group, user);
        var second = await lab.OpenAsync(Policy(2, Reader(group)));
        await second.ReconcileAsync();
        var paused = (await lab.StateAsync()).Rights;

        // Act
        await second.StatusAsync(Hr, user, true);

        // Assert
        Assert.Empty(paused);
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_OneAccountLosesAndAnotherGainsARight_KeepsTheOverlappingRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.AddAccountAsync("second");
        var old = await lab.GroupAsync(Hr, "old");
        var both = await lab.GroupAsync(Hr, "both");
        var added = await lab.GroupAsync(Hr, "added");
        var first = await lab.OpenAsync(Policy(1, Right(old, "leaving"), Right(both, "shared")));
        var one = await first.UserAsync(Hr, true);
        lab.Host.Resolves = "second";
        var two = await first.UserAsync(Hr, true, "two");
        await first.MembersAsync(Hr, old, one);
        await first.MembersAsync(Hr, both, one);
        await first.MembersAsync(Hr, added, two, one);
        var second = await lab.OpenAsync(Policy(2, Right(added, "shared"), Right(added, "joining")));

        // Act
        await second.ReconcileAsync();
        await second.ReconcileAsync("second");

        // Assert
        Assert.Equal("joining shared", (await lab.StateAsync()).Rights);
        Assert.Equal("joining shared", (await lab.StateAsync("second")).Rights);
        Assert.DoesNotContain("shared", lab.Host.Applied[^2].RemoveProviderRights);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    public async Task PreviewAsync_NewLeadingSourceUnderAnOverride_ProposesTheDesiredStatusApartFromIt(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var first = await lab.OpenAsync(Policy(1));
        await first.UserAsync(Hr, true);
        var partner = await first.UserAsync(Csv, false);
        await first.OverrideAsync(true);
        await LockAsync(lab);
        var second = await lab.OpenAsync(Changed(2, "leader"));

        // Act
        var preview = await second.Admin.PreviewAsync(Hr, "app", Main, TestCancellationToken);
        await second.ReconcileAsync();

        // Assert
        Assert.Equal((false, true, true), (preview.ProposedStatus, preview.SecurityLocked, preview.OverridePresent));
        var state = await second.InspectAsync(Csv, partner);
        Assert.Equal((false, true), (state.DesiredActive, state.LocalStatusOverride));
        Assert.Equal((ScimAccountStatusOrigin.SourceValue, 2L), (state.DesiredOrigin, state.DesiredGeneration));
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    public async Task ReconcileAsync_StatusReleasedByARule_HandsItsDecisionToTheApplication(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, true);
        var second = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 2, null, [])
            {
                LinkedTenants = ["partner"],
                HandoverStatus = (desired, _) => desired != true,
            });

        lab.Clock.Now += TimeSpan.FromHours(3);

        // Act
        await second.ReconcileAsync();

        // Assert
        var state = await second.InspectAsync(Hr, user);
        Assert.Equal((ScimAccountStatusOrigin.HandedOver, null), (state.DesiredOrigin, state.DesiredActive));
        Assert.False((await lab.StateAsync()).Effective);
        var recorded = await lab.ReadAsync(db => db
            .Set<ScimAccountEvent>()
            .SingleAsync(row => row.Generation == 2, TestCancellationToken));

        Assert.Equal(ScimAccountStatusOrigin.HandedOver, recorded.DesiredOrigin);
        Assert.Equal(lab.Clock.Now.UtcTicks, recorded.UtcTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_StatusReleasedWithoutAKnownStatus_ThrowsAndKeepsTheGeneration(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, null, [])
            {
                LinkedTenants = ["partner"],
                AggregateStatus = (_, _) => null,
            });

        var user = await first.UserAsync(Hr);
        var second = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 2, null, []) { LinkedTenants = ["partner"] });

        // Act
        var error = await Record.ExceptionAsync(() => second.Admin.ReconcileAsync(
            Hr,
            "app",
            Main,
            1,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        var fresh = await lab.OpenAsync(
            first.Services.GetRequiredService<ScimAccountMapping<ScimAccountLabDb>>()
                .Policy);

        Assert.Equal(1, (await fresh.InspectAsync(Hr, user)).Generation);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_StatusRuleChangedBesideOverrideLockDetachAndPause_KeepsEachDecision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var partner = await lab.GroupAsync(Csv, "partners");
        var first = await lab.OpenAsync(Policy(1, Reader(group), Partner(partner, "writer")));
        var leader = await first.UserAsync(Hr, true);
        var other = await first.UserAsync(Csv, false);
        await first.MembersAsync(Hr, group, leader);
        await first.MembersAsync(Csv, partner, other);
        await first.OverrideAsync(true);
        await LockAsync(lab);
        await first.DetachAsync(Hr, leader);
        var second = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 2, "hr", [Reader(group), Partner(partner, "writer")])
            {
                LinkedTenants = ["partner"],
                LostLeaderStatus = null,
            });

        // Act
        await second.ReconcileAsync();

        // Assert
        var ended = await second.InspectAsync(Hr, leader);
        var live = await second.InspectAsync(Csv, other);
        Assert.True(ended.Detached);
        Assert.Equal(ScimAccountPauseReason.SourceInactive, live.PauseReason);
        Assert.True(live.LocalStatusOverride);
        Assert.Equal((ScimAccountStatusOrigin.LostLeader, 1), (live.DesiredOrigin, live.DesiredGeneration));
        Assert.Equal(new ScimLabState(false, false, ""), await lab.StateAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_NewStatusSourceInTheDurableVariant_EndsAfterAnEarlierActivation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var first = await lab.OpenAsync(Policy(1));
        await first.UserAsync(Hr, true);
        await first.UserAsync(Csv, false);
        var second = await lab.OpenAsync(Changed(2, "leader"));
        var refused = await Record.ExceptionAsync(() => second.ReconcileAsync());
        await first.DeliverAsync();
        var activation = lab.Recipient.Received[0];
        var restarted = await lab.OpenAsync(Changed(2, "leader"));
        await restarted.ReconcileAsync();
        await restarted.ActivateDeliveryAsync(1);
        await restarted.DeliverAsync();

        // Act
        lab.Recipient.Apply(activation.Operation, activation.Payload);

        // Assert
        Assert.IsType<ScimProtocolException>(refused);
        Assert.True(
            activation
                .Payload
                .GetProperty("effectiveActive")
                .GetBoolean());

        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MessageOfAnotherGeneration_IsBlockedWithoutARecipientCall(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var first = await lab.OpenAsync(Policy(1));
        await first.UserAsync(Hr, true);
        await first.DeliverAsync();
        await first.UserAsync(Csv, true);
        var second = await lab.OpenAsync(Policy(2));
        await second.ActivateDeliveryAsync(1);

        // Act
        var progress = await second.DeliverOneAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Single(lab.Recipient.Received);
        var blocked = await lab.ReadAsync(db => db
            .Set<ScimDeliveryMessage>()
            .SingleAsync(row => row.State == ScimDeliveryState.Blocked, TestCancellationToken));

        Assert.Equal("mapping-generation", blocked.OutcomeReason);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_NewGenerationActivatedDuringADelivery_LosesTheClaim(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var first = await lab.OpenAsync(Policy(1));
        await first.UserAsync(Hr, true);
        await first.DeliverAsync();
        await first.UserAsync(Csv, true);
        var second = await lab.OpenAsync(Policy(2));
        lab.Recipient.Delivering = () => second.ActivateDeliveryAsync(1);

        // Act
        var progress = await first.DeliverOneAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.ClaimLost, progress);
        Assert.Equal(
            1,
            await lab.ReadAsync(db => db
                .Set<ScimDeliveryMessage>()
                .CountAsync(row => row.State != ScimDeliveryState.Confirmed, TestCancellationToken)));
    }

    private static ScimGroupRight Right(
        string group,
        string right
    ) => new("hr", group, right, right);

    /// <summary>Creates a user in a child group whose parent group is mapped.</summary>
    private static async Task<(string Parent, string User)> ArrangeNestedAsync(
        ScimAccountLab lab,
        bool includeIndirect
    )
    {
        var parent = await lab.GroupAsync(Hr, "parent");
        var child = await lab.GroupAsync(Hr, "child");
        var first = await lab.OpenAsync(Policy(1, Reader(parent, includeIndirect)));
        var user = await first.UserAsync(Hr, true);
        await first.MembersAsync(Hr, child, user);
        await first.MembersAsync(Hr, parent, child);
        await first.DeliverAsync();

        return (parent, user);
    }
}
