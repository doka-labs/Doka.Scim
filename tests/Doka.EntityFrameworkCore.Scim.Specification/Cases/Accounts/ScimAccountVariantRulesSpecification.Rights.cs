using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_LinkedAgainAndANewGeneration_StampsTheContribution(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, user) = await ArrangeReaderAsync(lab);
        var first = await lab.OpenAsync(Policy(1, Reader(group)));
        var initial = Assert.Single(await ContributionsAsync(lab));
        await first.DetachAsync(Hr, user);
        await first.LinkAsync(Hr, user);
        var relinked = Assert.Single(await ContributionsAsync(lab));
        var link = await first.InspectAsync(Hr, user);
        var second = await lab.OpenAsync(Policy(2, Reader(group)));

        // Act
        await second.ReconcileAsync();

        // Assert
        var current = Assert.Single(await ContributionsAsync(lab));
        Assert.Equal((1L, 1L), (initial.LinkRevision, initial.Generation));
        Assert.Equal((link.Revision, 1L), (relinked.LinkRevision, relinked.Generation));
        Assert.Equal(((await second.InspectAsync(Hr, user)).Revision, 2L), (current.LinkRevision, current.Generation));
    }

    [Theory]
    [DatabaseLines]
    public async Task MembersAsync_TwoTenantsWithTheSameSourceName_KeepSeparateContributions(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var partner = await lab.GroupAsync(PartnerHr, "partners");
        var run = await lab.OpenAsync(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                null,
                [Reader(group), new ScimGroupRight("hr", partner, "read", "reader", Tenant: "partner")])
            {
                LinkedTenants = ["partner"],
            });

        await run.MembersAsync(Hr, group, await run.UserAsync(Hr));
        await run.MembersAsync(PartnerHr, partner, await run.UserAsync(PartnerHr));

        // Act
        await run.MembersAsync(Hr, group);

        // Assert
        Assert.Equal(
            partner,
            Assert.Single(await ContributionsAsync(lab))
                .GroupId);

        Assert.Equal("reader", (await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    public async Task MembersAsync_WithdrawalAfterTheApplicationGrantedTheSameRight_KeepsTheLocalGrant(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var (group, _) = await ArrangeReaderAsync(lab);
        await GrantLocallyAsync(lab, "reader");
        var run = await lab.OpenAsync(Policy(1, Reader(group)));

        // Act
        await run.MembersAsync(Hr, group);

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
        Assert.Equal("reader", await lab.LocalRightsAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    public async Task MembersAsync_WithdrawalWithoutAProofOfOwnership_Returns409AndKeepsTheMembership(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var (group, user) = await ArrangeReaderAsync(lab);
        lab.Host.RefuseWithdrawal = true;
        var run = await lab.OpenAsync(Policy(1, Reader(group)));

        // Act
        var error = await Record.ExceptionAsync(() => run.MembersAsync(Hr, group));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal("reader", (await lab.StateAsync()).Rights);
        var fresh = await lab.OpenAsync(Policy(1, Reader(group)));
        var stored = await fresh.Store.GetAsync(Hr, ScimIdentityResourceTypes.Group, group, TestCancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(
            user,
            stored
                .Resource
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task MembersAsync_RightThatNeedsTwoSources_IsGrantedOnlyWithBoth(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await GrantLocallyAsync(lab, "local");
        var group = await lab.GroupAsync(Hr, "readers");
        var partner = await lab.GroupAsync(Csv, "partners");
        var run = await lab.OpenAsync(
            Aggregating(
                contributions => contributions
                    .GroupBy(item => item.Right, StringComparer.Ordinal)
                    .Where(rights => rights
                            .Select(item => item.Source)
                            .Distinct(StringComparer.Ordinal)
                            .Count()
                        == 2)
                    .Select(rights => rights.Key),
                Reader(group),
                Partner(partner)));

        await run.MembersAsync(Hr, group, await run.UserAsync(Hr, true));
        var single = (await lab.StateAsync()).Rights;

        // Act
        await run.MembersAsync(Csv, partner, await run.UserAsync(Csv, true));

        // Assert
        Assert.Empty(single);
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
        Assert.Equal("local", await lab.LocalRightsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task MembersAsync_RuleReturnsARightWithoutAContribution_GrantsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var run = await lab.OpenAsync(Aggregating(_ => ["owner"], Reader(group)));
        lab.Host.Resolves = null;
        var user = await run.UserAsync(Hr, true);
        await run.MembersAsync(Hr, group, user);

        // Act
        var error = await Record.ExceptionAsync(() => run.LinkAsync(Hr, user));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext, false)]
    [DatabaseLines(ScimAccountVariant.SameContext, true)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, false)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, true)]
    [DatabaseLines(ScimAccountVariant.Durable, false)]
    [DatabaseLines(ScimAccountVariant.Durable, true)]
    public async Task StatusAsync_SuppressedRight_DisappearsWhileItsContributionStays(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant,
        bool everything
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        await GrantLocallyAsync(lab, "local");
        await ArrangeReaderAsync(lab);
        Suppress(lab, everything, true);
        var run = await lab.OpenAsync(
            Policy(
                1,
                Reader(
                    Assert.Single(await ContributionsAsync(lab))
                        .GroupId)));

        await run.OverrideAsync(true);
        await run.DeliverAsync();
        var suppressed = (await lab.StateAsync()).Rights;
        var contributions = await ContributionsAsync(lab);
        Suppress(lab, everything, false);

        // Act
        await run.OverrideAsync(null);
        await run.DeliverAsync();

        // Assert
        Assert.Empty(suppressed);
        Assert.Single(contributions);
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
        Assert.Equal("local", await lab.LocalRightsAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task MembersAsync_NestedMember_GetsOnlyTheRightOfTheIndirectRule(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var parent = await lab.GroupAsync(Hr, "parent");
        var child = await lab.GroupAsync(Hr, "child");
        var run = await lab.OpenAsync(
            Policy(
                1,
                new ScimGroupRight("hr", parent, "direct", "direct"),
                new ScimGroupRight("hr", parent, "nested", "nested", true)));

        await run.MembersAsync(Hr, child, await run.UserAsync(Hr, true));
        await run.MembersAsync(Hr, parent, child);
        await run.DeliverAsync();
        var joined = (await lab.StateAsync()).Rights;

        // Act
        await run.MembersAsync(Hr, parent);
        await run.DeliverAsync();

        // Assert
        Assert.Equal("nested", joined);
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    private static void Suppress(
        ScimAccountLab lab,
        bool everything,
        bool suppress
    )
    {
        lab.Host.SuppressAll = everything && suppress;
        if (!everything && suppress)
        {
            lab.Host.Suppressed.Add("reader");
        }
        else
        {
            lab.Host.Suppressed.Clear();
        }
    }

    private static Task<List<ScimAccountRight>> ContributionsAsync(
        ScimAccountLab lab
    ) => lab.ReadAsync(db => db
        .Set<ScimAccountRight>()
        .ToListAsync(TestCancellationToken));

    private static ScimAccountPolicy Aggregating(
        Func<IReadOnlyList<ScimAccountContribution>, IEnumerable<string>> rule,
        params ScimGroupRight[] rights
    ) => new("tenant", "app", 1, "hr", rights)
    {
        LinkedTenants = ["partner"],
        AggregateRights = rule,
    };
}
