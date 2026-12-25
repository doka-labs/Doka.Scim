namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task ReplaceAsync_LocalGrantDuringTheWithdrawalOfTheLastContribution_KeepsTheGrant(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var readers = await ArrangeTwoReadersAsync(line, rights => Policy(rights: rights));
        var grant = line.GrantBesideTheNextEffect("reader");

        // Act
        await line.WithRetryAsync(() => line.SetMembersAsync(Hr, readers.HrGroup, "hr-readers"));
        await grant;

        // Assert
        var account = await line.ReadAsync();
        Assert.Empty(account.Rights);
        Assert.Equal("local,reader", account.LocalRights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_WithdrawalRepeatedAfterALocalGrant_KeepsTheGrant(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var readers = await ArrangeTwoReadersAsync(line, rights => Policy(rights: rights));
        await line.SetMembersAsync(Hr, readers.HrGroup, "hr-readers");
        await line.ChangeLocallyAsync(account => account.LocalRights = "reader");

        // Act
        await line.SetMembersAsync(Hr, readers.HrGroup, "hr-readers");

        // Assert
        Assert.Equal("reader", (await line.ReadAsync()).LocalRights);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task DetachAsync_LocalGrantDuringTheWithdrawal_KeepsTheGrant(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var other = await ArrangeSharedRightAsync(line);
        var grant = line.GrantBesideTheNextEffect("writer");

        // Act
        await line.WithRetryAsync(() => line.DetachAsync(Csv, other));
        await grant;

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["reader"], account.Rights);
        Assert.Equal("local,writer", account.LocalRights);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task ReconcileAsync_LocalGrantDuringTheWithdrawalOfARule_KeepsTheGrant(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await ArrangeTwoReadersAsync(line, rights => Policy(rights: rights));
        await line.RegisterAsync(Policy(generation: 2));
        var grant = line.GrantBesideTheNextEffect("reader");

        // Act
        await line.WithRetryAsync(() => line.ReconcileAsync());
        await grant;

        // Assert
        var account = await line.ReadAsync();
        Assert.Empty(account.Rights);
        Assert.Equal("local,reader", account.LocalRights);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_OneOfTwoCarriersOfARightRemoved_KeepsTheRight(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var readers = await ArrangeTwoReadersAsync(line, rights => Policy(rights: rights));
        await line.SetMembersAsync(Csv, readers.CsvGroup, "csv-readers", readers.CsvUser);
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2, rights: Right(Csv, readers.CsvGroup, "reader")));

        // Act
        await line.ReconcileAsync();

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["reader"], account.Rights);
        Assert.Equal("local", account.LocalRights);
        Assert.Equal(["reader"], await line.ContributionsAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task ReconcileAsync_HostRefusesTheWithdrawalOfARule_KeepsTheEarlierGeneration(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await ArrangeTwoReadersAsync(line, rights => Policy(rights: rights));
        await line.RegisterAsync(Policy(generation: 2));
        line.Host.RefusedReason = "reconcile";

        // Act
        var error = await Record.ExceptionAsync(() => line.ReconcileAsync());

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await line.RestartAsync();
        Assert.Equal(["reader"], (await line.ReadAsync()).Rights);
        Assert.Equal(
            [AccountLine.Identity(Alice)],
            await line.Admin.PendingGenerationAsync(Hr, "app", 10, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MemberOfAnUnmappedGroupWithTheNameOfAMappedOne_GrantsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var mapped = await line.CreateGroupAsync(Hr, "readers");
        var namesake = await line.CreateGroupAsync(Csv, "readers");
        await line.RegisterAsync(Policy(rights: Right(Hr, mapped, "reader")));
        var csv = await line.CreateUserAsync(Csv, true);

        // Act
        await line.SetMembersAsync(Csv, namesake, "readers", csv);

        // Assert
        Assert.Empty((await line.ReadAsync()).Rights);
        Assert.Empty(await line.ContributionsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_UserWithTwoPathsPaused_WithdrawsOnlyTheInheritedRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var paths = await ArrangeTwoPathsAsync(line);

        // Act
        await line.SetActiveAsync(Hr, paths.Member, false);

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["writer"], account.Rights);
        Assert.Equal("local", account.LocalRights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_UserWithTwoPathsActiveAgain_RestoresTheInheritedRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var paths = await ArrangeTwoPathsAsync(line);
        await line.SetActiveAsync(Hr, paths.Member, false);

        // Act
        await line.SetActiveAsync(Hr, paths.Member, true);

        // Assert
        Assert.Equal(["reader", "writer"], (await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_UserWithTwoPaths_WithdrawsOnlyTheInheritedRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var paths = await ArrangeTwoPathsAsync(line);

        // Act
        await line.DetachAsync(Hr, paths.Member);

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["writer"], account.Rights);
        Assert.Equal("local", account.LocalRights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_RuleOfAnInheritedRightRemoved_WithdrawsOnlyThatRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var paths = await ArrangeTwoPathsAsync(line);
        await line.RegisterAsync(Policy(generation: 2, rights: Right(Csv, paths.Writers, "writer")));

        // Act
        await line.ReconcileAsync();

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["writer"], account.Rights);
        Assert.Equal("local", account.LocalRights);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task DeleteAsync_RoleOfTheGroupWithALocalMember_ReportsTheOwnershipConflict(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), mapping: new RoleMapping());
        var group = await line.CreateMappedGroupAsync(Hr, "role");
        await line.AddLocalRoleMemberAsync(group);

        // Act
        var error = await Record.ExceptionAsync(() => line.DeleteGroupAsync(Hr, group));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task DeleteAsync_RoleOfTheGroupWithALocalMember_KeepsTheGroupAndTheMember(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), mapping: new RoleMapping());
        var group = await line.CreateMappedGroupAsync(Hr, "role");
        await line.AddLocalRoleMemberAsync(group);
        var journal = await line.CountJournalAsync();

        // Act
        var refused = await Record.ExceptionAsync(() => line.DeleteGroupAsync(Hr, group));

        // Assert
        Assert.NotNull(refused);
        await line.RestartAsync();
        Assert.NotNull(await line.Store.GetAsync(Hr, ScimIdentityResourceTypes.Group, group, TestCancellationToken));

        Assert.Equal(1, await line.Db.RoleMembers.CountAsync(TestCancellationToken));
        Assert.Equal(journal, await line.CountJournalAsync());
    }

    /// <summary>
    /// Reaches one user through two groups below a root whose indirect members read, beside a direct writer right of
    /// the other source.
    /// </summary>
    private static async Task<TwoPaths> ArrangeTwoPathsAsync(
        AccountLine line
    )
    {
        var root = await line.CreateGroupAsync(Hr, "root");
        var left = await line.CreateGroupAsync(Hr, "left");
        var right = await line.CreateGroupAsync(Hr, "right");
        var writers = await line.CreateGroupAsync(Csv, "writers");
        await line.RegisterAsync(
            Policy(rights: [Right(Hr, root, "reader", indirect: true), Right(Csv, writers, "writer")]));

        var hr = await line.CreateUserAsync(Hr, true);
        var csv = await line.CreateUserAsync(Csv, true);
        await line.SetMembersAsync(Csv, writers, "writers", csv);
        await line.SetMembersAsync(Hr, left, "left", hr);
        await line.SetMembersAsync(Hr, right, "right", hr);
        await line.SetMembersAsync(Hr, root, "root", left, right);

        return new TwoPaths(writers, hr);
    }

    private sealed record TwoPaths(
        string Writers,
        string Member
    );
}
