using System.Collections.Immutable;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext, true)]
    [DatabaseLines(ScimAccountPath.SameContext, false)]
    [DatabaseLines(ScimAccountPath.SharedConnection, true)]
    [DatabaseLines(ScimAccountPath.SharedConnection, false)]
    [DatabaseLines(ScimAccountPath.Durable, true)]
    [DatabaseLines(ScimAccountPath.Durable, false)]
    public async Task ReplaceAsync_ActiveRemovedUnderARemovalRule_AppliesTheRule(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path,
        bool rule
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(RemovalRule(rule));
        var user = await line.CreateUserAsync(Hr, !rule);

        // Act
        await line.SetActiveAsync(Hr, user, null);

        // Assert
        Assert.Equal(rule, await line.DesiredAsync());
        Assert.Equal(rule, (await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReplaceAsync_ActiveRemovedFromALockedAccountUnderAnActivatingRule_StaysIneffective(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(RemovalRule(true));
        var user = await line.CreateUserAsync(Hr, false);
        await line.ChangeLocallyAsync(account => account.SecurityLocked = true);

        // Act
        await line.SetActiveAsync(Hr, user, null);

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReplaceAsync_ExplicitActiveAfterTheRemovalRule_ReplacesItsStatus(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(RemovalRule(false));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SetActiveAsync(Hr, user, null);

        // Act
        await line.SetActiveAsync(Hr, user, true);

        // Assert
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(true, false, true)]
    [DatabaseLines(null, true, true)]
    [DatabaseLines(null, false, false)]
    [DatabaseLines(false, true, false)]
    public async Task DetachAsync_LeaderUnderALossRule_AppliesTheRule(
        int databaseLevel,
        int efLevel,
        bool? rule,
        bool active,
        bool expected
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(LostLeaderRule(rule));
        var user = await line.CreateUserAsync(Hr, active);

        // Act
        await line.DetachAsync(Hr, user);

        // Assert
        Assert.Equal(expected, await line.DesiredAsync());
        Assert.Equal(expected, (await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(true, false, true)]
    [DatabaseLines(null, true, true)]
    [DatabaseLines(null, false, false)]
    public async Task DeleteAsync_LeaderUnderALossRule_AppliesTheRule(
        int databaseLevel,
        int efLevel,
        bool? rule,
        bool active,
        bool expected
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(LostLeaderRule(rule));
        var user = await line.CreateUserAsync(Hr, active);
        await line.CreateUserAsync(Csv, true);

        // Act
        await line.DeleteUserAsync(Hr, user);

        // Assert
        Assert.Equal(expected, (await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_NonLeadingLink_LeavesTheStatusOfTheLeader(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, true);
        var other = await line.CreateUserAsync(Csv, false);

        // Act
        await line.DetachAsync(Csv, other);

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_NonLeadingUser_LeavesTheStatusOfTheLeader(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        await line.CreateUserAsync(Hr, true);
        var other = await line.CreateUserAsync(Csv, false);

        // Act
        await line.DeleteUserAsync(Csv, other);

        // Assert
        Assert.True(await line.DesiredAsync());
        Assert.True((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_LeaderWritesWithANewCredential_KeepsItsLinkAndItsLead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);
        var before = await line.InspectAsync(Hr, user);
        var rotated = new ScimProvisioningScope(Hr.TenantId, Hr.SourceId, "rotated-credential");

        // Act
        await line.SetActiveAsync(rotated, user, false);

        // Assert
        var after = await line.InspectAsync(Hr, user);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(before.Account, after.Account);
        Assert.False((await line.ReadAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AnotherAttributeOfAnInactiveUser_KeepsTheStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, false);

        // Act
        await line.PatchUserAsync(Hr, user, """{"op":"replace","path":"displayName","value":"Renamed"}""");

        // Assert
        Assert.False(await line.DesiredAsync());
        Assert.True(await line.HasActiveAsync(Hr, user));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ActiveSetAndRemovedInOneRequest_KeepsTheLastCommittedStatus(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, false);

        // Act
        await line.PatchUserAsync(
            Hr,
            user,
            """{"op":"replace","path":"active","value":true},{"op":"remove","path":"active"}""");

        // Assert
        Assert.False(await line.DesiredAsync());
        Assert.False(await line.HasActiveAsync(Hr, user));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ActiveRemovedAndSetInOneRequest_TakesTheSetValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);

        // Act
        await line.PatchUserAsync(
            Hr,
            user,
            """{"op":"remove","path":"active"},{"op":"add","path":"active","value":false}""");

        // Assert
        Assert.False(await line.DesiredAsync());
        Assert.True(await line.HasActiveAsync(Hr, user));
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task SetStatusOverrideAsync_ReleasedAfterTheHistoryWasPurged_ReturnsToTheKeptInactiveStatus(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, false);
        await line.SetActiveAsync(Hr, user, null);
        await line.OverrideStatusAsync(true);
        await line.SettleAsync();
        await line.PurgeHistoryAsync();
        await line.RegisterAsync(Policy());

        // Act
        await line.OverrideStatusAsync(null);

        // Assert
        Assert.False(await line.DesiredAsync());
        Assert.False((await line.ReadAsync()).Effective);
    }

    private static ScimAccountPolicy RemovalRule(
        bool? removed
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        RemovedActiveStatus = removed,
    };

    private static ScimAccountPolicy LostLeaderRule(
        bool? lost
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        LostLeaderStatus = lost,
    };

    private static ImmutableArray<ScimPatchOperation> Patch(
        string operations
    ) => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""" + operations + "]}"),
        ScimIdentityResourceTypes.User);
}
