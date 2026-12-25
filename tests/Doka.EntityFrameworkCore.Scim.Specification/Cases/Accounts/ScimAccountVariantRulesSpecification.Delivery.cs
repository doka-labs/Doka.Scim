using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines("detached", false, "")]
    [DatabaseLines("deleted", false, "")]
    [DatabaseLines("paused", false, "")]
    [DatabaseLines("active-removed", false, "")]
    [DatabaseLines("relinked", true, "reader")]
    [DatabaseLines("left-group", true, "")]
    public async Task DeliverAsync_CopiesOfEarlierMessagesAfterTheLast_KeepTheLastState(
        int databaseLevel,
        int efLevel,
        string change,
        bool effective,
        string rights
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var group = await lab.GroupAsync(Hr, "readers");
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        var user = await run.UserAsync(Hr, true);
        await run.MembersAsync(Hr, group, user);
        await ChangeAsync(run, change, group, user);
        await run.DeliverAsync();
        var delivered = await lab.StateAsync();

        // Act
        foreach (var (operation, payload) in lab.Recipient.Received.ToArray())
        {
            lab.Recipient.Apply(operation, payload);
        }

        // Assert
        Assert.Equal(new ScimLabState(effective, false, rights), delivered);
        Assert.Equal(delivered, await lab.StateAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_InitialStatusRepeatedAfterAnExplicitOne_KeepsTheExplicitOneOnOneAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        lab.Host.Created.Add("main");
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr);
        await run.StatusAsync(Hr, user, true);
        await run.DeliverAsync();
        var (operation, payload) = lab.Recipient.Received[0];

        // Act
        lab.Recipient.Apply(operation, payload);

        // Assert
        Assert.False(
            payload
                .GetProperty("effectiveActive")
                .GetBoolean());

        Assert.True((await lab.StateAsync()).Effective);
        Assert.Equal(
            1,
            await lab.ReadAsync(db => db
                .Set<ScimAccountRecord>()
                .CountAsync(TestCancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_PauseBeforeItsDelivery_ShowsThePauseWhileTheTargetStillHoldsTheRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        await run.DeliverAsync();
        await run.StatusAsync(Hr, user, false);

        // Act
        var state = await run.InspectAsync(Hr, user);

        // Assert
        Assert.Equal(ScimAccountPauseReason.SourceInactive, state.PauseReason);
        Assert.Equal("reader", (await lab.StateAsync()).Rights);
        await run.DeliverAsync();
        Assert.Empty((await lab.StateAsync()).Rights);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_AccountLockedAtTheTargetAfterTheWrite_StaysIneffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, false);
        await run.DeliverAsync();
        await run.StatusAsync(Hr, user, true);
        lab.Recipient.Accounts["main"].Locked = true;

        // Act
        await run.DeliverAsync();

        // Assert
        Assert.True((await run.InspectAsync(Hr, user)).DesiredActive);
        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_UserRelinkedBeforeTheDelivery_SendsEachAccountOnlyItsOwnEffects(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        await lab.AddAccountAsync("second", false);
        var (group, user) = await ArrangeReaderAsync(lab);
        var run = await lab.OpenAsync(Policy(1, Reader(group)));
        await run.DetachAsync(Hr, user);
        await run.LinkAsync(Hr, user, "second");

        // Act
        await run.DeliverAsync();

        // Assert
        Assert.Equal(new ScimLabState(false, false, ""), await lab.StateAsync());
        Assert.Equal(new ScimLabState(true, false, "reader"), await lab.StateAsync("second"));
        Assert.Single(
            lab.Recipient.Received,
            item => item
                    .Payload
                    .GetProperty("account")
                    .GetString()
                == "second");
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_SecondSourceOfAnAccount_NamesBothLinksAndThePrecedingRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Policy(1));
        await run.UserAsync(Hr, true);
        await run.UserAsync(Csv, true);

        // Act
        await run.DeliverAsync();

        // Assert
        var (first, second) = (lab.Recipient.Received[0], lab.Recipient.Received[1]);
        Assert.Equal(
            JsonValueKind.Null,
            first.Payload.GetProperty("previousTargetRevision")
                .ValueKind);

        Assert.Equal(
            first.Operation.ResourceRevision,
            second
                .Payload
                .GetProperty("previousTargetRevision")
                .GetInt64());

        Assert.Equal(1, second.Operation.Generation);
        Assert.Equal(
            2,
            second
                .Payload
                .GetProperty("linkVersions")
                .GetArrayLength());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task DeliverAsync_EndOfALinkRepeatedAfterAnUnknownOutcome_KeepsItsIdentityAndTime(
        int databaseLevel,
        int efLevel,
        bool detached
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Policy(3));
        var user = await run.UserAsync(Hr, true);
        await run.DeliverAsync();
        lab.Clock.Now += TimeSpan.FromHours(2);
        var changed = lab.Clock.Now;
        await EndAsync(run, user, detached);
        lab.Recipient.Interrupted = true;
        RequireProgress(ScimDeliveryProgress.Retrying, await run.DeliverOneAsync());
        lab.Clock.Now += TimeSpan.FromMinutes(1);

        // Act
        await run.DeliverAsync();

        // Assert
        var (first, repeated) = (lab.Recipient.Received[^2], lab.Recipient.Received[^1]);
        Assert.Equal(first.Operation, repeated.Operation);
        Assert.Equal(first.Payload.GetRawText(), repeated.Payload.GetRawText());
        Assert.Equal(3, repeated.Operation.Generation);
        Assert.Equal(
            changed,
            repeated
                .Payload
                .GetProperty("changed")
                .GetDateTimeOffset());

        Assert.Equal(
            1,
            repeated
                .Payload
                .GetProperty("linkVersions")
                .GetArrayLength());

        Assert.False(repeated.Payload.TryGetProperty("deletionOrigin", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_DurableTargetOutOfReachBesideALocalProjection_KeepsTheLocalEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Recipient.Unavailable = true;
        await lab.EditAsync(async db => (await db.Accounts.SingleAsync(TestCancellationToken)).Administrative = false);

        var run = await lab.OpenAsync(
            Policy(1),
            null,
            services
                => services.AddScimDurableAccountProjection<ScimAccountLabDb, ScimAccountLabHost, ScimAccountRecipient>(
                    new ScimAccountPolicy("tenant", "remote", 1, "hr", []),
                    "account-admin"));

        await run.UserAsync(Hr, true);

        // Act
        var progress = await run.DeliverOneAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Retrying, progress);
        Assert.True((await lab.StateAsync()).Effective);
        Assert.Empty(lab.Recipient.Received);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_StatusTakenBackAfterAHandover_KeepsTheSourceValueAgainstTheOldMessage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, true);
        await first.DeliverAsync();
        var released = await lab.OpenAsync(
            new ScimAccountPolicy("tenant", "app", 2, null, []) { LinkedTenants = ["partner"] });

        await released.ReconcileAsync();
        await released.ActivateDeliveryAsync(1);
        await released.StatusAsync(Hr, user, false);
        await released.DeliverAsync();
        var duringRelease = await lab.StateAsync();
        var resumed = await lab.OpenAsync(Policy(3));
        await resumed.ReconcileAsync();
        await resumed.ActivateDeliveryAsync(2);
        await resumed.DeliverAsync();

        // Act
        foreach (var (operation, payload) in lab.Recipient.Received.ToArray())
        {
            lab.Recipient.Apply(operation, payload);
        }

        // Assert
        Assert.True(duringRelease.Effective);
        Assert.False((await lab.StateAsync()).Effective);
    }

    private static void RequireProgress(
        ScimDeliveryProgress expected,
        ScimDeliveryProgress actual
    )
    {
        if (actual != expected)
        {
            throw new InvalidOperationException($"The arranged delivery ended with {actual}.");
        }
    }

    private static async Task ChangeAsync(
        ScimAccountLabRun run,
        string change,
        string group,
        string user
    )
    {
        switch (change)
        {
            case "detached" or "deleted":
                await EndAsync(run, user, change == "detached");

                break;
            case "paused":
                await run.StatusAsync(Hr, user, false);

                break;
            case "active-removed":
                await run.StatusAsync(Hr, user, false);
                await run.StatusAsync(Hr, user, null);

                break;
            case "relinked":
                await run.DetachAsync(Hr, user);
                await run.LinkAsync(Hr, user);

                break;
            default:
                await run.MembersAsync(Hr, group);

                break;
        }
    }
}
