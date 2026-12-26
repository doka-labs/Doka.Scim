using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task DetachAsync_OneOfTwoLinksWithTheSameRight_WithdrawsOnlyItsOwnRight(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var other = await ArrangeSharedRightAsync(line);

        // Act
        await line.DetachAsync(Csv, other);

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["reader"], account.Rights);
        Assert.Equal("local", account.LocalRights);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    public async Task DetachAsync_HostRefusesTheWithdrawal_KeepsTheLinkAndItsRights(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var other = await ArrangeSharedRightAsync(line);
        line.Host.RefusedReason = "detach";

        // Act
        var error = await Record.ExceptionAsync(() => line.DetachAsync(Csv, other));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await line.RestartAsync();
        Assert.False((await line.InspectAsync(Csv, other)).Detached);
        Assert.Equal(["reader", "reader", "writer"], await line.ContributionsAsync());
        Assert.Equal(["reader", "writer"], (await line.ReadAsync()).Rights);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task DetachAsync_TransferRule_HandsOnlyTheWithdrawnRightsToTheApplication(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var other = await ArrangeSharedRightAsync(line, transfer: true);

        // Act
        await line.DetachAsync(Csv, other);

        // Assert
        var account = await line.ReadAsync();
        Assert.Equal(["reader"], account.Rights);
        Assert.Equal("local,writer", account.LocalRights);
        Assert.True(account.Effective);
        Assert.False(account.Marker);
        Assert.True((await line.InspectAsync(Csv, other)).Detached);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_MarkerRuleForEveryDetach_MarksTheAccountThatKeepsALink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(MarkerRule(ScimAccountDetachMarker.OnDetach));
        await line.CreateUserAsync(Hr, true);
        var other = await line.CreateUserAsync(Csv, true);
        var journal = await line.CountJournalAsync();

        // Act
        await line.DetachAsync(Csv, other);

        // Assert
        Assert.True((await line.ReadAsync()).Marker);
        Assert.Null(line.Host.Last.DeletionOrigin);
        Assert.Equal(journal, await line.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_MarkerRuleForTheFinalDetach_LeavesTheAccountThatKeepsALinkUnmarked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(MarkerRule(ScimAccountDetachMarker.OnFinalDetach));
        await line.CreateUserAsync(Hr, true);
        var other = await line.CreateUserAsync(Csv, true);

        // Act
        await line.DetachAsync(Csv, other);

        // Assert
        Assert.False((await line.ReadAsync()).Marker);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_LastLinkUnderTheMarkerRuleForTheFinalDetach_MarksTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(MarkerRule(ScimAccountDetachMarker.OnFinalDetach));
        var user = await line.CreateUserAsync(Hr, true);

        // Act
        await line.DetachAsync(Hr, user);

        // Assert
        Assert.True((await line.ReadAsync()).Marker);
        Assert.Null(line.Host.Last.DeletionOrigin);
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_DefaultMarkerRule_KeepsAMarkerOfTheApplication(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy());
        var user = await line.CreateUserAsync(Hr, true);
        await line.ChangeLocallyAsync(account => account.Marker = true);

        // Act
        await line.DetachAsync(Hr, user);

        // Assert
        Assert.True((await line.ReadAsync()).Marker);
        Assert.False(line.Host.Last.SignalDeletionMarker);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RefusedDetachMarkerDeliveredAgain_KeepsItsOperationAndTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(MarkerRule(ScimAccountDetachMarker.OnDetach));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SettleAsync();
        await line.DetachAsync(Hr, user);
        line.Receiver.NextOutcome = ScimTargetOutcome.Transient;
        await line.Dispatcher.DispatchAsync(TestCancellationToken);
        line.Clock.Now += TimeSpan.FromSeconds(30);
        await line.RestartAsync();

        // Act
        await line.SettleAsync();

        // Assert
        var refused = line.Receiver.Delivered[^2];
        var repeated = line.Receiver.Delivered[^1];
        Assert.Equal(refused.Operation.OperationId, repeated.Operation.OperationId);
        Assert.Equal(refused.Operation.Generation, repeated.Operation.Generation);
        Assert.Equal(
            refused
                .Values
                .GetProperty("changed")
                .GetDateTimeOffset(),
            repeated
                .Values
                .GetProperty("changed")
                .GetDateTimeOffset());

        Assert.False(repeated.Values.TryGetProperty("deletionOrigin", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DetachMarkerRefused_ShowsTheEndedLinkBeforeTheMarker(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(MarkerRule(ScimAccountDetachMarker.OnDetach));
        var user = await line.CreateUserAsync(Hr, true);
        await line.SettleAsync();
        await line.DetachAsync(Hr, user);
        line.Receiver.NextOutcome = ScimTargetOutcome.Transient;

        // Act
        var progress = await line.Dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Retrying, progress);
        Assert.True((await line.InspectAsync(Hr, user)).Detached);
        Assert.Equal(1, await line.CountWaitingAsync());
        Assert.False((await line.ReadUnsettledAsync()).Marker);
    }

    private static ScimAccountPolicy MarkerRule(
        ScimAccountDetachMarker marker
    ) => new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        DetachMarker = marker,
    };

    /// <summary>
    /// Links the leading HR user and a CSV user to one account: both carry the reader right, only the CSV user carries
    /// the writer right.
    /// </summary>
    private static async Task<string> ArrangeSharedRightAsync(
        AccountLine line,
        bool transfer = false,
        ScimDeliveryOptions? options = null
    )
    {
        var hr = await line.CreateGroupAsync(Hr, "hr-readers");
        var readers = await line.CreateGroupAsync(Csv, "csv-readers");
        var writers = await line.CreateGroupAsync(Csv, "csv-writers");
        await line.RegisterAsync(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                "hr",
                [Right(Hr, hr, "reader"), Right(Csv, readers, "reader"), Right(Csv, writers, "writer")])
            {
                LinkedTenants = ["partner"],
                TransferWithdrawnRightsOnDetach = transfer,
            },
            options: options);

        var leader = await line.CreateUserAsync(Hr, true);
        var other = await line.CreateUserAsync(Csv, true);
        await line.SetMembersAsync(Hr, hr, "hr-readers", leader);
        await line.SetMembersAsync(Csv, readers, "csv-readers", other);
        await line.SetMembersAsync(Csv, writers, "csv-writers", other);
        await line.SettleAsync();

        return other;
    }
}
