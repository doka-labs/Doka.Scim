using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    private const string ChangedRules = "Account rules changed without an authorized new generation.";

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task MembersAsync_GroupRuleMissingUnderTheSameGeneration_KeepsTheGrantedRight(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var group = await lab.GroupAsync(Hr, "readers");
        var approved = await lab.OpenAsync(Policy(1, Reader(group)));
        await approved.MembersAsync(Hr, group, await approved.UserAsync(Hr, true));
        await approved.DeliverAsync();
        var faulty = await lab.OpenAsync(Policy(1));

        // Act
        var error = await Record.ExceptionAsync(() => faulty.MembersAsync(Hr, group));

        // Assert
        Assert.Equal(
            ChangedRules,
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal("reader", (await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_FirstUserAfterAChangeUnderTheSameGeneration_CreatesNoUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var approved = await lab.OpenAsync(Policy(1));
        await approved.UserAsync(Hr, true);
        await lab.AddAccountAsync("second");
        lab.Host.Resolves = "second";
        var faulty = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, null, []) { LinkedTenants = ["partner"] });

        // Act
        var error = await Record.ExceptionAsync(() => faulty.UserAsync(Hr, true, "two"));

        // Assert
        Assert.Equal(
            ChangedRules,
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal(
            1,
            await lab.ReadAsync(db => db
                .Set<ScimResourceRecord>()
                .CountAsync(row => row.ResourceType == "User", TestCancellationToken)));
    }

    [Theory]
    [DatabaseLines("leader")]
    [DatabaseLines("new-account")]
    [DatabaseLines("existing-account")]
    [DatabaseLines("removed-active")]
    [DatabaseLines("lost-leader")]
    [DatabaseLines("aggregate")]
    [DatabaseLines("handover")]
    [DatabaseLines("pause")]
    [DatabaseLines("detach-marker")]
    public async Task StatusAsync_RuleChangedUnderTheSameGeneration_LeavesTheUserUnchanged(
        int databaseLevel,
        int efLevel,
        string rule
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var approved = await lab.OpenAsync(Policy(1));
        var user = await approved.UserAsync(Hr, true);
        var faulty = await lab.OpenAsync(Changed(1, rule));

        // Act
        var error = await Record.ExceptionAsync(() => faulty.StatusAsync(Hr, user, false));

        // Assert
        Assert.Equal(
            ChangedRules,
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.True((await faulty.InspectAsync(Hr, user)).SourceActive);
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_RuleChangedUnderTheSameGeneration_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var approved = await lab.OpenAsync(Policy(1));
        await approved.UserAsync(Hr, true);
        var faulty = await lab.OpenAsync(Changed(1, "lost-leader"));

        // Act
        var error = await Record.ExceptionAsync(() => faulty.Admin.PreviewAsync(
            Hr,
            "app",
            Main,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            ChangedRules,
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_RuleChangedInANewGeneration_AcceptsLaterWrites(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, true);
        var second = await lab.OpenAsync(Changed(2, "removed-active"));
        await second.ReconcileAsync();

        // Act
        await second.StatusAsync(Hr, user, null);

        // Assert
        Assert.False((await second.InspectAsync(Hr, user)).DesiredActive);
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_OnlyTheRetentionChanged_AcceptsTheWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, true);
        var second = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, "hr", [])
            {
                LinkedTenants = ["partner"],
                Retention = new ScimAccountRetention { Events = TimeSpan.FromDays(30) },
            });

        // Act
        await second.StatusAsync(Hr, user, false);

        // Assert
        Assert.False((await second.InspectAsync(Hr, user)).DesiredActive);
    }

    /// <summary>Creates the default policy with one changed rule.</summary>
    private static ScimAccountPolicy Changed(
        long generation,
        string rule
    ) => new(
        "tenant",
        "app",
        generation,
        rule == "leader"
            ? "csv"
            : "hr",
        [])
    {
        LinkedTenants = ["partner"],
        NewAccountActive = rule == "new-account",
        ExistingAccountActive = rule == "existing-account"
            ? true
            : null,
        RemovedActiveStatus = rule == "removed-active"
            ? false
            : null,
        LostLeaderStatus = rule == "lost-leader"
            ? null
            : false,
        AggregateStatus = rule == "aggregate"
            ? (_, desired) => desired
            : null,
        HandoverStatus = rule == "handover"
            ? (desired, _) => desired
            : null,
        PauseWhenInactive = rule != "pause",
        DetachMarker = rule == "detach-marker"
            ? ScimAccountDetachMarker.OnDetach
            : ScimAccountDetachMarker.Preserve,
    };

    /// <summary>Maps a group of the HR source to the reader right.</summary>
    private static ScimGroupRight Reader(
        string group,
        bool includeIndirect = false,
        string mapping = "read"
    ) => new("hr", group, mapping, "reader", includeIndirect);

    /// <summary>Maps a group of the partner's CSV source to a right.</summary>
    private static ScimGroupRight Partner(
        string group,
        string right = "reader"
    ) => new("csv", group, "partner-read", right, Tenant: "partner");
}
