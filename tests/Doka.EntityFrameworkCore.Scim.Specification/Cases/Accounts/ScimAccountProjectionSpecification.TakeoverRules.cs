using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// What a takeover carries over and what it leaves: the rights of the old link end, the profile follows the new
/// User, the status stays, and a deleted or an uncovered User takes nothing over.
/// </summary>
public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_UnlinkedUserWithTheKeyOfALinkedUserOfItsTenant_TakesTheAccountOver(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        var current = await takeover.CreateAsync(Hr, "new-login", PersonKey);
        var old = await takeover.CreateLinkedAsync(Hr, "old-login");

        // Act
        await takeover.ReplaceAsync(
            Hr,
            current,
            new JsonObject
            {
                ["userName"] = "new-login",
                ["externalId"] = PersonKey,
                ["displayName"] = "Changed",
                ["active"] = true,
            });

        // Assert
        Assert.Equal(
            ((Account, false), (Account, true)),
            (await takeover.LinkAsync(Hr, current), await takeover.LinkAsync(Hr, old)));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_KeyOfALinkedUser_WithdrawsTheRightsOfTheOldLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var group = await Takeover
            .Create(db, Hr)
            .CreateGroupAsync(PartnerHr, "readers", []);

        var takeover = Takeover.Create(
            db,
            Hr,
            [new ScimGroupRight("hr", group, "readers", "reader", Tenant: "partner")]);

        var old = await takeover.CreateLinkedAsync(PartnerHr, "old-login");
        await takeover.ReplaceGroupAsync(PartnerHr, group, "readers", [old]);
        RequireOutcome(1, (await ProviderRights(db)).Length);

        // Act
        await takeover.CreateAsync(Hr, "new-login", PersonKey);

        // Assert
        Assert.Empty(await ProviderRights(db));
        Assert.Empty(
            await db
                .Set<ScimAccountRight>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_KeyOfALinkedUser_TakesTheProfileFromTheNewUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr, profile: ManagedProfile(1, ["hr"]));
        takeover.Host.Automatic = true;
        await takeover.CreateAsync(PartnerHr, "old-login", PersonKey, "Old Name");
        takeover.Host.Automatic = false;

        // Act
        await takeover.CreateAsync(Hr, "new-login", PersonKey, "New Name");

        // Assert
        Assert.Equal("New Name", (await db.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_KeyOfALeadingUserFromAnotherSource_KeepsTheAccountActive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        await takeover.CreateLinkedAsync(PartnerHr, "old-login");
        var staff = new ScimProvisioningScope("tenant", "staff", "admin");

        // Act
        var current = await takeover.CreateAsync(staff, "new-login", PersonKey);

        // Assert
        var link = await takeover.Admin.InspectAsync(staff, "app", current, TestCancellationToken)
            ?? throw new InvalidOperationException("The new link is missing.");

        Assert.Equal((Account, true), (link.Account, link.DesiredActive));
        Assert.True((await db.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_KeyOfADeletedLinkedUser_LeavesTheNewUserUnlinked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        var old = await takeover.CreateLinkedAsync(Hr, "old-login");
        await takeover.DeleteAsync(Hr, old);

        // Act
        var current = await takeover.CreateAsync(Hr, "new-login", PersonKey);

        // Assert
        Assert.Null((await takeover.Admin.InspectAsync(Hr, "app", current, TestCancellationToken))?.Account);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_UserOfATenantOutsideThePolicy_StagesNoLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        takeover.Host.Automatic = true;

        // Act
        await takeover.CreateAsync(new ScimProvisioningScope("elsewhere", "hr", "admin"), "outside", PersonKey);

        // Assert
        Assert.Empty(
            await db
                .Set<ScimAccountLink>()
                .ToListAsync(TestCancellationToken));
    }
}
