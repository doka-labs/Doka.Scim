using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    /// <summary>Keeps the account active while any source reports it active.</summary>
    private static ScimAccountPolicy AnySourceRule => new("tenant", "app", 1, null, [])
    {
        LinkedTenants = ["partner"],
        AggregateStatus = (sources, _) => sources.Any(source => source.Active == true),
    };

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RightOfOneSourceUnderATwoSourceRule_GrantsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);

        // Act
        await ArrangeTwoReadersAsync(line, TwoSourceRule);

        // Assert
        var account = await line.ReadAsync();
        Assert.Empty(account.Rights);
        Assert.Equal("local", account.LocalRights);
        Assert.Equal(["reader"], await line.ContributionsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RightOfBothSourcesUnderATwoSourceRule_GrantsItWithBothOrigins(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var readers = await ArrangeTwoReadersAsync(line, TwoSourceRule);

        // Act
        await line.SetMembersAsync(Csv, readers.CsvGroup, "csv-readers", readers.CsvUser);

        // Assert
        Assert.Equal(["reader"], (await line.ReadAsync()).Rights);
        Assert.Equal(
            ["csv", "hr"],
            line
                .Host
                .Last
                .Contributions
                .Select(item => item.Source)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_OneSourceWithdrawsUnderATwoSourceRule_KeepsOnlyTheLocalRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var readers = await ArrangeTwoReadersAsync(line, TwoSourceRule);
        await line.SetMembersAsync(Csv, readers.CsvGroup, "csv-readers", readers.CsvUser);
        await line.ChangeLocallyAsync(account => account.LocalRights = "reader");

        // Act
        await line.SetMembersAsync(Hr, readers.HrGroup, "hr-readers");

        // Assert
        var account = await line.ReadAsync();
        Assert.Empty(account.Rights);
        Assert.Equal("reader", account.LocalRights);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_GrantReplayedAfterItsWithdrawalUnderATwoSourceRule_GrantsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        var readers = await ArrangeTwoReadersAsync(line, TwoSourceRule);
        await line.SetMembersAsync(Csv, readers.CsvGroup, "csv-readers", readers.CsvUser);
        await line.SettleAsync();
        var grant = line.Receiver.Delivered.Count - 1;
        await line.SetMembersAsync(Hr, readers.HrGroup, "hr-readers");
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(grant);

        // Assert
        Assert.Empty((await line.ReadUnsettledAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_BothSourcesJoinAtTheSameTimeUnderATwoSourceRule_GrantsTheRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        var readers = await ArrangeTwoReadersAsync(line, TwoSourceRule);
        await line.SetMembersAsync(Hr, readers.HrGroup, "hr-readers");
        var other = line.StoreBesideTheNextEffect(store => SetMembersAsync(
            store,
            Csv,
            readers.CsvGroup,
            "csv-readers",
            readers.CsvUser));

        // Act
        await line.WithRetryAsync(() => line.SetMembersAsync(Hr, readers.HrGroup, "hr-readers", readers.HrUser));
        await other;

        // Assert
        Assert.Equal(["reader"], (await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_LastActiveSourceUnderAnAnySourceRule_StopsTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(AnySourceRule);
        await line.CreateUserAsync(Hr, false);
        var csv = await line.CreateUserAsync(Csv, true);

        // Act
        await line.SetActiveAsync(Csv, csv, false);

        // Assert
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_OneActiveSourceUnderAnAnySourceRule_KeepsTheAccountActive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(AnySourceRule);
        await line.CreateUserAsync(Hr, false);

        // Act
        await line.CreateUserAsync(Csv, true);

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_HostSuppressesOneRight_WithdrawsItAndKeepsItsContribution(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await ArrangeSharedRightAsync(line);
        await line.ChangeLocallyAsync(account => account.LocalRights = "reader");
        line.Host.Suppressed = new HashSet<string>(StringComparer.Ordinal) { "reader" };

        // Act
        await line.ReconcileAsync();

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["writer"], account.Rights);
        Assert.Equal("reader", account.LocalRights);
        Assert.Equal(["reader", "reader", "writer"], await line.ContributionsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_HostSuppressesEveryRight_WithdrawsThemAndKeepsTheirContributions(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await ArrangeSharedRightAsync(line);
        line.Host.SuppressesAll = true;

        // Act
        await line.ReconcileAsync();

        // Assert
        var account = await line.ReadAsync();
        Assert.Empty(account.Rights);
        Assert.Equal("local", account.LocalRights);
        Assert.Equal(["reader", "reader", "writer"], await line.ContributionsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_HostEndsTheSuppression_GrantsTheRightsAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await ArrangeSharedRightAsync(line);
        line.Host.SuppressesAll = true;
        await line.ReconcileAsync();
        line.Host.SuppressesAll = false;

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.Equal(["reader", "writer"], (await line.ReadAsync()).Rights);
    }

    /// <summary>Grants a right only when both sources contribute it.</summary>
    private static ScimAccountPolicy TwoSourceRule(
        params ScimGroupRight[] rights
    ) => new("tenant", "app", 1, "hr", rights)
    {
        LinkedTenants = ["partner"],
        AggregateRights = contributions => contributions
            .GroupBy(item => item.Right, StringComparer.Ordinal)
            .Where(group => group
                    .Select(item => item.Source)
                    .Distinct(StringComparer.Ordinal)
                    .Count()
                > 1)
            .Select(group => group.Key),
    };

    /// <summary>Links a user of both sources, each a member of its own mapped reader group.</summary>
    private static async Task<TwoReaders> ArrangeTwoReadersAsync(
        AccountLine line,
        Func<ScimGroupRight[], ScimAccountPolicy> policy
    )
    {
        var hrGroup = await line.CreateGroupAsync(Hr, "hr-readers");
        var csvGroup = await line.CreateGroupAsync(Csv, "csv-readers");
        await line.RegisterAsync(policy([Right(Hr, hrGroup, "reader"), Right(Csv, csvGroup, "reader")]));
        var hr = await line.CreateUserAsync(Hr, true);
        var csv = await line.CreateUserAsync(Csv, true);
        await line.SetMembersAsync(Hr, hrGroup, "hr-readers", hr);

        return new TwoReaders(hrGroup, csvGroup, hr, csv);
    }

    private sealed record TwoReaders(
        string HrGroup,
        string CsvGroup,
        string HrUser,
        string CsvUser
    );
}
