using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext, ScimWithdrawnRightsRule.Withdraw, "", "")]
    [DatabaseLines(ScimAccountVariant.SameContext, ScimWithdrawnRightsRule.Keep, "reader", "")]
    [DatabaseLines(ScimAccountVariant.SameContext, ScimWithdrawnRightsRule.Transfer, "", "reader")]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, ScimWithdrawnRightsRule.Withdraw, "", "")]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, ScimWithdrawnRightsRule.Keep, "reader", "")]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, ScimWithdrawnRightsRule.Transfer, "", "reader")]
    public async Task ReconcileAsync_GroupRuleRemoved_AppliesTheRuleForWithdrawnRights(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant,
        ScimWithdrawnRightsRule rule,
        string provider,
        string local
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        await ArrangeReaderAsync(lab);
        var second = await lab.OpenAsync(Withdrawing(2, rule));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal(provider, (await lab.StateAsync()).Rights);
        Assert.Equal(local, await lab.LocalRightsAsync());
    }

    [Theory]
    [DatabaseLines(ScimWithdrawnRightsRule.Withdraw, "", "")]
    [DatabaseLines(ScimWithdrawnRightsRule.Keep, "reader", "")]
    [DatabaseLines(ScimWithdrawnRightsRule.Transfer, "", "reader")]
    public async Task DeliverAsync_GroupRuleRemovedByAGeneration_AppliesTheRuleForWithdrawnRights(
        int databaseLevel,
        int efLevel,
        ScimWithdrawnRightsRule rule,
        string provider,
        string local
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        await ArrangeReaderAsync(lab);
        var second = await lab.OpenAsync(Withdrawing(2, rule));
        await second.ReconcileAsync();
        await second.ActivateDeliveryAsync(1);

        // Act
        await second.DeliverAsync();

        // Assert
        Assert.Equal(provider, (await lab.StateAsync()).Rights);
        Assert.Equal(local, string.Join(' ', lab.Recipient.Accounts["main"].LocalRights));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_KeptRight_NamesItsEarlierGenerationAsOrigin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await ArrangeReaderAsync(lab);
        var second = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Keep));

        // Act
        await second.ReconcileAsync();

        // Assert
        var contribution = Assert.Single(lab.Host.Applied[^1].Contributions);
        Assert.Equal((1, "read", "reader"), (contribution.Generation, contribution.MappingId, contribution.Right));
        Assert.Equal(2, lab.Host.Applied[^1].Generation);
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_KeptRight_ListsNoRemovedRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await ArrangeReaderAsync(lab);
        var second = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Keep));

        // Act
        var preview = await second.Admin.PreviewAsync(Hr, "app", Main, TestCancellationToken);

        // Assert
        Assert.Empty(preview.RemovedRights);
    }

    [Theory]
    [DatabaseLines]
    public async Task MembersAsync_MemberOfAKeptRightLeavesTheGroup_WithdrawsTheRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, _) = await ArrangeReaderAsync(lab);
        var second = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Keep));
        await second.ReconcileAsync();

        // Act
        await second.MembersAsync(Hr, group);

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_MemberLeftBeforeTheKeepingGeneration_WithdrawsTheRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var (group, _) = await ArrangeReaderAsync(lab);
        var unmapped = new EfScimStore<ScimAccountLabDb>(
            lab.OpenContext(),
            new ScimUserNamePreparation(),
            lab.Clock,
            []);

        await unmapped.ReplaceAsync(
            Hr,
            ScimIdentityResourceTypes.Group,
            group,
            ScimResourceInputValidator.Parse(
                """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"readers"}"""u8.ToArray(),
                ScimIdentityResourceTypes.Group),
            null,
            TestCancellationToken);

        var second = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Keep));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_TransferOfARightThatAnotherSourceStillGrants_KeepsTheProviderRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var partner = await lab.GroupAsync(Csv, "partners");
        var first = await lab.OpenAsync(Policy(1, Reader(group), Partner(partner)));
        await first.MembersAsync(Hr, group, await first.UserAsync(Hr, true));
        await first.MembersAsync(Csv, partner, await first.UserAsync(Csv, true));
        var second = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Transfer, Partner(partner)));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
        Assert.Empty(lab.Host.Transfers);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_TransferOfASuppressedRight_HandsNothingToTheHost(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await ArrangeReaderAsync(lab);
        lab.Host.Suppressed.Add("reader");
        var second = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Transfer));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal(["reader"], lab.Host.Applied[^1].RemoveProviderRights);
        Assert.Empty(lab.Host.Transfers);
        Assert.Empty(await lab.LocalRightsAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task ReconcileAsync_SecondAttemptAfterAFailedWithdrawal_WithdrawsTheRightOnce(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        await ArrangeReaderAsync(lab);
        var interrupted = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Withdraw));
        lab.Host.Applying = _ => throw new InvalidOperationException("The application stopped.");
        lab.Recipient.Unavailable = true;
        var failure = await Record.ExceptionAsync(() => interrupted.ReconcileAsync());
        await interrupted.ActivateDeliveryAsync(1);
        var unavailable = variant == ScimAccountVariant.Durable
            ? await interrupted.DeliverOneAsync()
            : ScimDeliveryProgress.Idle;

        lab.Host.Applying = null;
        lab.Recipient.Unavailable = false;
        lab.Clock.Now += TimeSpan.FromMinutes(1);
        var restarted = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Withdraw));

        // Act
        if (variant != ScimAccountVariant.Durable)
        {
            await restarted.ReconcileAsync();
        }

        await restarted.DeliverAsync();

        // Assert
        Assert.Equal(variant != ScimAccountVariant.Durable, failure is not null);
        Assert.NotEqual(ScimDeliveryProgress.Confirmed, unavailable);
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    /// <summary>Creates an active HR user whose group grants the reader right, and delivers it.</summary>
    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_GrantOfTheOldRuleStillWaits_IsRefusedUntilItsDeliveryAndThenWithdraws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        await GrantLocallyAsync(lab, "local");
        var group = await lab.GroupAsync(Hr, "readers");
        var first = await lab.OpenAsync(Policy(1, Reader(group)));
        await first.MembersAsync(Hr, group, await first.UserAsync(Hr, true));
        var early = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Withdraw));
        var refused = await Record.ExceptionAsync(() => early.ReconcileAsync());
        await first.DeliverAsync();
        var granted = lab.Recipient.Received[^1];
        var second = await lab.OpenAsync(Withdrawing(2, ScimWithdrawnRightsRule.Withdraw));
        await second.ReconcileAsync();
        await second.ActivateDeliveryAsync(1);
        await second.DeliverAsync();

        // Act
        lab.Recipient.Apply(granted.Operation, granted.Payload);

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(refused)
                .Status);

        Assert.Empty((await lab.StateAsync()).Rights);
    }

    private static async Task<(string Group, string User)> ArrangeReaderAsync(
        ScimAccountLab lab
    )
    {
        var group = await lab.GroupAsync(Hr, "readers");
        var first = await lab.OpenAsync(Policy(1, Reader(group)));
        var user = await first.UserAsync(Hr, true);
        await first.MembersAsync(Hr, group, user);
        await first.DeliverAsync();

        return (group, user);
    }

    private static ScimAccountPolicy Withdrawing(
        long generation,
        ScimWithdrawnRightsRule rule,
        params ScimGroupRight[] rights
    ) => new("tenant", "app", generation, "hr", rights)
    {
        LinkedTenants = ["partner"],
        WithdrawnRights = rule,
    };
}
