using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task DetachAsync_NameTheApplicationChanged_KeepsThatName(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SettleAsync();
        await line.ChangeLocallyAsync(account => account.Name = "application");

        // Act
        await line.DetachAsync(Hr, user);

        // Assert
        Assert.Equal("application", (await line.ReadAsync()).Name);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task DetachAsync_OwnerOfANameUnderAnOverride_KeepsTheOverride(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.OverrideFieldAsync(NameOverride("manual"));

        // Act
        await line.DetachAsync(Hr, user);

        // Assert
        Assert.Equal("manual", (await line.ReadAsync()).Name);
        var field = await line.InspectNameAsync();
        Assert.True(field.HasOverride);
        Assert.False(field.Managed);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task DetachAsync_ClearingRuleUnderAnOverride_KeepsTheOverride(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), NameProfile(clear: true));
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.OverrideFieldAsync(NameOverride("manual"));

        // Act
        await line.DetachAsync(Hr, user);

        // Assert
        Assert.Equal("manual", (await line.ReadAsync()).Name);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task DetachAsync_HostRefusesTheClearing_KeepsTheLinkAndTheName(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), NameProfile(clear: true));
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        line.Host.RefusedReason = "detach";

        // Act
        var error = await Record.ExceptionAsync(() => line.DetachAsync(Hr, user));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await line.RestartAsync();
        Assert.False((await line.InspectAsync(Hr, user)).Detached);
        Assert.Equal("source", (await line.ReadAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_ClearingOfADurableAccount_ShowsTheEndedMaintenanceBeforeTheClearedName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile(clear: true));
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SettleAsync();

        // Act
        await line.DetachAsync(Hr, user);

        // Assert
        Assert.False((await line.InspectNameAsync()).Managed);
        Assert.Equal(1, await line.CountWaitingAsync());
        Assert.Equal("source", (await line.ReadUnsettledAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ClearingAfterTheDetach_ConfirmsTheClearedName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile(clear: true));
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SettleAsync();
        await line.DetachAsync(Hr, user);

        // Act
        var progress = await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(0, await line.CountWaitingAsync());
        Assert.Null((await line.ReadUnsettledAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ApplicationTookTheNameOverBeforeTheClearing_KeepsItsName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile(clear: true));
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SettleAsync();
        await line.DetachAsync(Hr, user);
        await line.ChangeLocallyAsync(account =>
        {
            account.Name = "application";
            account.KeepsName = true;
        });

        // Act
        await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal("application", (await line.ReadUnsettledAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_NameChangeStillWaitingAtTheDetach_KeepsTheNameOfTheApplication(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, true, "second");
        await line.DetachAsync(Hr, user);
        await line.ChangeLocallyAsync(account => account.Name = "application");

        // Act
        await line.SettleAsync();

        // Assert
        Assert.Equal("application", (await line.ReadUnsettledAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ReleasedFieldRemovedBeforeAWaitingNameChange_KeepsTheNameOfTheApplication(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(
            new ScimAccountPolicy("tenant", "app", 1, "hr", [])
            {
                Retention = new ScimAccountRetention { ReleasedProfileFields = TimeSpan.FromDays(1) },
            },
            NameProfile());

        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, true, "second");
        await line.DetachAsync(Hr, user);
        await line.ChangeLocallyAsync(account => account.Name = "application");
        line.Clock.Now += TimeSpan.FromDays(2);
        var removed = await line
            .Services
            .GetRequiredService<IScimAccountDataMaintenance>()
            .PurgeDueAsync(100, TestCancellationToken);

        // Act
        await line.SettleAsync();

        // Assert
        Assert.Equal(1, removed);
        Assert.Equal("application", (await line.ReadUnsettledAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OverrideStillWaitingAtTheDetach_DeliversTheOverride(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SettleAsync();
        await line.OverrideFieldAsync(NameOverride("manual"));
        await line.DetachAsync(Hr, user);

        // Act
        await line.SettleAsync();

        // Assert
        Assert.Equal("manual", (await line.ReadUnsettledAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_LinkedAgainAfterAWaitingNameChange_AppliesTheCurrentName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.SettleAsync();
        await line.SetActiveAsync(Hr, user, true, "second");
        await line.DetachAsync(Hr, user);
        await line.SetActiveAsync(Hr, user, true, "third");
        await line.LinkAsync(Hr, user);

        // Act
        await line.SettleAsync();

        // Assert
        Assert.Equal("third", (await line.ReadUnsettledAsync()).Name);
        Assert.True((await line.InspectNameAsync()).Managed);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_NameEffectReplayedAfterTheDetach_KeepsTheNameOfTheApplication(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.DetachAsync(Hr, user);
        await line.SettleAsync();
        await line.ChangeLocallyAsync(account => account.Name = "application");

        // Act
        await line.Receiver.ReplayAsync(0);

        // Assert
        Assert.Equal("application", (await line.ReadUnsettledAsync()).Name);
    }

    private static ScimManagedProfile<AppAccount> NameProfile(
        long generation = 1,
        bool clear = false,
        string[]? sources = null
    ) => new(
        "tenant",
        "app",
        generation,
        new ScimProfileMap<AppAccount>(
                ScimIdentityResourceTypes.User,
                "profile",
                generation.ToString(CultureInfo.InvariantCulture))
            .Text(
                "displayName",
                row => row.Name,
                localOverride: row => row.KeepsName
                    ? new ScimLocalOverride<string?>(true, row.Name)
                    : default)
            .Compile(),
        [new ScimProfileOwner(nameof(AppAccount.Name), sources ?? ["hr"], ClearOnRelease: clear)]);

    private static ScimLocalOverride<JsonElement> NameOverride(
        string value
    ) => new(true, JsonSerializer.SerializeToElement(value));
}
