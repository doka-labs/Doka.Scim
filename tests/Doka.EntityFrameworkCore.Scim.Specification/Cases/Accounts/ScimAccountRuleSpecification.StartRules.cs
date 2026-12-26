using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines(null, true)]
    [DatabaseLines(true, true)]
    [DatabaseLines(false, false)]
    public async Task CreateUserAsync_NewAccountUnderAnActiveStartRule_StartsWithTheExpectedStatus(
        int databaseLevel,
        int efLevel,
        bool? active,
        bool expected
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        line.Host.NewlyCreated = true;
        await line.RegisterAsync(StartRule(created: true));

        // Act
        await line.CreateUserAsync(Hr, active);

        // Assert
        Assert.Equal(expected, await line.DesiredAsync());
        Assert.Equal(expected, (await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_NewLockedAccountUnderAnActiveStartRule_StaysIneffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        line.Host.NewlyCreated = true;
        await line.ChangeLocallyAsync(account => account.SecurityLocked = true);
        await line.RegisterAsync(StartRule(created: true));

        // Act
        await line.CreateUserAsync(Hr, null);

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(false, null, false)]
    [DatabaseLines(true, null, true)]
    [DatabaseLines(false, true, true)]
    [DatabaseLines(true, false, false)]
    public async Task CreateUserAsync_ExistingAccountUnderAStartRule_StartsWithTheExpectedStatus(
        int databaseLevel,
        int efLevel,
        bool rule,
        bool? active,
        bool expected
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.ChangeLocallyAsync(account => account.Administrative = !rule);
        await line.RegisterAsync(StartRule(existing: rule));

        // Act
        await line.CreateUserAsync(Hr, active);

        // Assert
        Assert.Equal(expected, await line.DesiredAsync());
        Assert.Equal(expected, (await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_ExistingLockedAccountUnderAnActiveStartRule_StaysIneffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.ChangeLocallyAsync(account => account.SecurityLocked = true);
        await line.RegisterAsync(StartRule(existing: true));

        // Act
        await line.CreateUserAsync(Hr, null);

        // Assert
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_NonLeadingLinkUnderAnInactiveStartRule_LeavesTheAccountEffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(StartRule(existing: false));
        await line.CreateUserAsync(Hr, true);

        // Act
        await line.CreateUserAsync(Csv, null);

        // Assert
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_NewAccountUnderTheRuleForExistingAccounts_IgnoresThatRule(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        line.Host.NewlyCreated = true;
        await line.RegisterAsync(StartRule(existing: true));

        // Act
        await line.CreateUserAsync(Hr, null);

        // Assert
        Assert.False(await line.DesiredAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_StartedAccountWrittenWithoutActive_KeepsItsStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        line.Host.NewlyCreated = true;
        await line.RegisterAsync(StartRule());
        var user = await line.CreateUserAsync(Hr, null);
        await line.SetActiveAsync(Hr, user, true);

        // Act
        await line.SetActiveAsync(Hr, user, null);

        // Assert
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_SecondSourceOfAStartedAccount_KeepsItsStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        line.Host.NewlyCreated = true;
        await line.RegisterAsync(StartRule());
        await line.CreateUserAsync(Hr, true);

        // Act
        await line.CreateUserAsync(Csv, null);

        // Assert
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_StartedAccountWithoutActive_KeepsItsStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        line.Host.NewlyCreated = true;
        await line.RegisterAsync(StartRule());
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetActiveAsync(Hr, user, null);
        await line.RegisterAsync(Policy(generation: 2));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_LockedAccountWithoutActive_TakesItsAdministrativeStatusAsTheBase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.ChangeLocallyAsync(account => account.SecurityLocked = true);
        await line.RegisterAsync(Policy());

        // Act
        var user = await line.CreateUserAsync(Hr, null);

        // Assert
        var link = await line.InspectAsync(Hr, user);
        Assert.True(link.DesiredActive);
        Assert.Null(link.SourceActive);
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_AccountUnderAStatusOverrideWithoutActive_TakesItsAdministrativeStatusAsTheBase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Csv, null);
        await line.OverrideStatusAsync(false);

        // Act
        await line.CreateUserAsync(Hr, null);

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_LinkedWithoutActive_StoresNoActiveAttribute(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());

        // Act
        var user = await line.CreateUserAsync(Hr, null);

        // Assert
        Assert.False(await line.HasActiveAsync(Hr, user));
    }

    private static ScimAccountPolicy StartRule(
        bool? existing = null,
        bool created = false
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        ExistingAccountActive = existing,
        NewAccountActive = created,
    };
}
