using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task DetachAsync_MemberOfAMappedGroup_WithdrawsTheRightAndLeavesTheResourceUnchanged(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        await GrantLocallyAsync(lab, "local");
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        var before = await SourceStateAsync(lab, run, group, user);

        // Act
        await run.DetachAsync(Hr, user);
        await run.DeliverAsync();

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
        Assert.Equal("local", await lab.LocalRightsAsync());
        Assert.Equal(before, await SourceStateAsync(lab, run, group, user));
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task DetachAsync_TransferOfWithdrawnRights_HandsTheRightToTheApplication(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var group = await lab.GroupAsync(Hr, "readers");
        var partner = await lab.GroupAsync(Csv, "partners");
        var run = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 1, "hr", [Reader(group), Partner(partner, "writer")])
            {
                LinkedTenants = ["partner"],
                TransferWithdrawnRightsOnDetach = true,
            });

        var user = await run.UserAsync(Hr, true);
        await run.MembersAsync(Hr, group, user);
        await run.MembersAsync(Csv, partner, await run.UserAsync(Csv, true));

        // Act
        await run.DetachAsync(Hr, user);
        await run.DeliverAsync();

        // Assert
        var local = variant == ScimAccountVariant.Durable
            ? string.Join(' ', lab.Recipient.Accounts["main"].LocalRights)
            : await lab.LocalRightsAsync();

        Assert.Equal("reader", local);
        Assert.Equal("writer", (await lab.StateAsync()).Rights);
        Assert.True((await run.InspectAsync(Hr, user)).Detached);
    }

    [Theory]
    [DatabaseLines]
    public async Task MembersAsync_DetachedUserJoinsAMappedGroup_StoresTheMembershipWithoutARight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        var user = await run.UserAsync(Hr, true);
        await run.DetachAsync(Hr, user);

        // Act
        var stored = await run.MembersAsync(Hr, group, user);

        // Assert
        Assert.Equal(
            1,
            stored
                .Resource
                .GetProperty("members")
                .GetArrayLength());

        Assert.True((await run.InspectAsync(Hr, user)).Detached);
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_AutomaticRelinkAfterADetach_LinksUnderTheOverrideAndTheLock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Relinking());
        var user = await run.UserAsync(Hr, true);
        await run.OverrideAsync(true);
        await run.DetachAsync(Hr, user);
        await LockAsync(lab);

        // Act
        await run.StatusAsync(Hr, user, false);

        // Assert
        var state = await run.InspectAsync(Hr, user);
        Assert.Equal((false, true), (state.Detached, state.LocalStatusOverride));
        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task StatusAsync_AutomaticRelinkToAnAccountOfAnotherUser_Returns409AndStaysDetached(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Relinking());
        var user = await run.UserAsync(Hr, true);
        await run.DetachAsync(Hr, user);
        await run.UserAsync(Hr, true, "two");

        // Act
        var error = await Record.ExceptionAsync(() => run.StatusAsync(Hr, user, false));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var fresh = await lab.OpenAsync(Relinking());
        Assert.True((await fresh.InspectAsync(Hr, user)).Detached);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RenamedLinkedUser_StillChangesTheSameAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.AddAccountAsync("second");
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        lab.Host.Resolves = "second";

        // Act
        await run.ReplaceAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            user,
            new JsonObject
            {
                ["userName"] = "renamed",
                ["externalId"] = "other",
                ["active"] = false,
            });

        // Assert
        Assert.Equal(Main, (await run.InspectAsync(Hr, user)).Account);
        Assert.False((await lab.StateAsync()).Effective);
        Assert.True((await lab.StateAsync("second")).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task StatusAsync_TwoConsecutiveScopes_UseTheirOwnContext(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);

        // Act
        await using var second = run.Provider.CreateAsyncScope();
        var store = second.ServiceProvider.GetRequiredService<EfScimStore<ScimAccountLabDb>>();
        await store.DeleteAsync(Hr, ScimIdentityResourceTypes.User, user, null, TestCancellationToken);
        await run.DeliverAsync();

        // Assert
        Assert.NotSame(
            run.Services.GetRequiredService<ScimAccountLabDb>(),
            second.ServiceProvider.GetRequiredService<ScimAccountLabDb>());

        Assert.False((await lab.StateAsync()).Effective);
    }

    /// <summary>Reads what a client of the source sees: both resources and the number of journal entries.</summary>
    private static async Task<(string User, string Group, int Journal)> SourceStateAsync(
        ScimAccountLab lab,
        ScimAccountLabRun run,
        string group,
        string user
    )
    {
        var person = await run.Store.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken);
        var members = await run.Store.GetAsync(Hr, ScimIdentityResourceTypes.Group, group, TestCancellationToken);
        var journal = await lab.ReadAsync(db => db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken));

        return (person?.Revision + person?.Resource.GetRawText(), members?.Revision + members?.Resource.GetRawText(),
            journal);
    }

    private static ScimAccountPolicy Relinking() => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        AutomaticallyRelink = true,
    };
}
