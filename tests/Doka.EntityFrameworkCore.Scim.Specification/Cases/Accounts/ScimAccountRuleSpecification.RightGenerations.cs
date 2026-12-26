namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_RuleSwitchedToIndirect_GrantsTheInheritedRight(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var root = await line.CreateGroupAsync(Hr, "root");
        var child = await line.CreateGroupAsync(Hr, "child");
        await line.RegisterAsync(Policy(rights: Right(Hr, root, "reader")));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetMembersAsync(Hr, child, "child", user);
        await line.SetMembersAsync(Hr, root, "root", child);
        await line.OverrideStatusAsync(false);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2, rights: Right(Hr, root, "reader", indirect: true)));

        // Act
        await line.ReconcileAsync();

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["reader"], account.Rights);
        Assert.Equal("local", account.LocalRights);
        Assert.False(account.Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_RuleSwitchedBackToDirect_WithdrawsOnlyTheInheritedRight(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var root = await line.CreateGroupAsync(Hr, "root");
        var child = await line.CreateGroupAsync(Hr, "child");
        await line.RegisterAsync(Policy(rights: Right(Hr, root, "reader", indirect: true)));
        var inherited = await line.CreateUserAsync(Hr, true);
        var direct = await line.CreateUserAsync(Hr, true, Bob);
        await line.SetMembersAsync(Hr, child, "child", inherited);
        await line.SetMembersAsync(Hr, root, "root", child, direct);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2, rights: Right(Hr, root, "reader")));

        // Act
        // WHY: One change of the rule covers every account of the target, and each account needs its own call.
        await line.ReconcileAsync();
        await line.ReconcileAsync(Bob);

        // Assert
        Assert.Empty((await line.ReadAsync()).Rights);
        Assert.Equal(["reader"], (await line.ReadAsync(Bob)).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_GroupAndModeReplacedTogether_GrantsTheCurrentMembersOnly(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var former = await line.CreateGroupAsync(Hr, "former");
        var current = await line.CreateGroupAsync(Hr, "current");
        var child = await line.CreateGroupAsync(Hr, "child");
        await line.RegisterAsync(Policy(rights: Right(Hr, former, "reader")));
        var leaving = await line.CreateUserAsync(Hr, true);
        var joining = await line.CreateUserAsync(Hr, true, Bob);
        var paused = await line.CreateUserAsync(Hr, false, Carol);
        await line.SetMembersAsync(Hr, former, "former", leaving);
        await line.SetMembersAsync(Hr, child, "child", joining, paused);
        await line.SetMembersAsync(Hr, current, "current", child);
        await line.RegisterAsync(Policy(generation: 2, rights: Right(Hr, current, "reader", indirect: true)));

        // Act
        // WHY: One change of the rule covers every account of the target, and each account needs its own call.
        await line.ReconcileAsync();
        await line.ReconcileAsync(Bob);
        await line.ReconcileAsync(Carol);

        // Assert
        Assert.Empty((await line.ReadAsync()).Rights);
        Assert.Equal(["reader"], (await line.ReadAsync(Bob)).Rights);
        Assert.Empty((await line.ReadAsync(Carol)).Rights);
        Assert.Equal(["reader", "reader"], await line.ContributionsAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task PendingGenerationAsync_RestartAfterTheFirstOfTwoAccounts_ListsTheSecond(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await ArrangeHalfChangedRightsAsync(line);

        // Act
        var pending = await line.Admin.PendingGenerationAsync(Hr, "app", 10, TestCancellationToken);

        // Assert
        Assert.Equal([AccountLine.Identity(Bob)], pending);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReplaceAsync_MembershipOfAChangedAccountDuringTheTransition_UsesTheNewRule(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var change = await ArrangeHalfChangedRightsAsync(line);

        // Act
        await line.SetMembersAsync(Hr, change.Writers, "writers", change.Second);

        // Assert
        Assert.Empty((await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_CorrectedRuleAfterAPartialChange_CompletesBothAccounts(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var change = await ArrangeHalfChangedRightsAsync(line);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 3, rights: Right(Hr, change.Readers, "auditor")));

        // Act
        // WHY: One change of the rule covers every account of the target, and each account needs its own call.
        await line.ReconcileAsync();
        await line.ReconcileAsync(Bob);

        // Assert
        Assert.Equal(["auditor"], (await line.ReadAsync()).Rights);
        Assert.Equal(["auditor"], (await line.ReadAsync(Bob)).Rights);
        Assert.Empty(await line.Admin.PendingGenerationAsync(Hr, "app", 10, TestCancellationToken));
    }

    /// <summary>
    /// Replaces the reader right of two accounts by the writer right of another group and stops after the first of
    /// them.
    /// </summary>
    private static async Task<HalfChange> ArrangeHalfChangedRightsAsync(
        AccountLine line
    )
    {
        var readers = await line.CreateGroupAsync(Hr, "readers");
        var writers = await line.CreateGroupAsync(Hr, "writers");
        await line.RegisterAsync(Policy(rights: Right(Hr, readers, "reader")));
        var first = await line.CreateUserAsync(Hr, true);
        var second = await line.CreateUserAsync(Hr, true, Bob);
        await line.SetMembersAsync(Hr, readers, "readers", first, second);
        await line.SetMembersAsync(Hr, writers, "writers", first, second);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2, rights: Right(Hr, writers, "writer")));
        await line.ReconcileAsync();
        await line.SettleAsync();
        await line.RestartAsync();

        return new HalfChange(readers, writers, second);
    }

    private sealed record HalfChange(
        string Readers,
        string Writers,
        string Second
    );
}
