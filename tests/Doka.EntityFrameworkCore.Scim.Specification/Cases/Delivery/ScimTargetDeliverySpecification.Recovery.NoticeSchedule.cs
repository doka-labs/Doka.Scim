namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_InitialNoticeDelay_HoldsTheOpeningNoticeUntilItIsDue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                AutomaticRecovery = false,
                InitialNoticeDelay = TimeSpan.FromMinutes(1),
            });

        await line.ArrangeBlockedDeactivationAsync();
        line.Clock.Advance(TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(1));
        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        var early = line.Notices.Items.Count;
        line.Clock.Advance(TimeSpan.FromTicks(1));

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal((0, 1), (early, line.Notices.Items.Count));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentStaysOpen_RemindsEveryFifteenMinutesAfterTheEscalation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();

        // Act
        // WHY: The cadence is one ordered sequence; every minute needs its own worker pass.
        await DispatchEveryMinuteAsync(line, 35);

        // Assert
        Assert.Equal([0, 5, 20, 35], ScheduledMinutes(line));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ConfiguredEscalationAndReminder_ReplaceTheDefaultCadence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                AutomaticRecovery = false,
                Escalation = TimeSpan.FromMinutes(2),
                Reminder = TimeSpan.FromMinutes(3),
            });

        await line.ArrangeBlockedDeactivationAsync();

        // Act
        // WHY: The cadence is one ordered sequence; every minute needs its own worker pass.
        await DispatchEveryMinuteAsync(line, 8);

        // Assert
        Assert.Equal([0, 2, 5, 8], ScheduledMinutes(line));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_PolicyChangedDuringAnIncident_ContinuesTheIncidentWithTheNewCadence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();
        line.Clock.Advance(TimeSpan.FromMinutes(1));
        var worker = await ChangePolicyAsync(
            line,
            line.Options with
            {
                Escalation = TimeSpan.FromMinutes(2),
                PolicyRevision = "2",
            });

        await worker.DispatchAsync(TestCancellationToken);

        // Act
        await DispatchEveryMinuteAsync(line, 1);

        // Assert
        Assert.Equal([0, 2], ScheduledMinutes(line));
        Assert.Equal(line.Notices.Items[0].IncidentId, line.Notices.Items[1].IncidentId);
        Assert.Equal(("1", "2"), (line.Notices.Items[0].PolicyRevision, line.Notices.Items[1].PolicyRevision));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OpeningNoticeAcknowledged_StillEscalates(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        line.Notices = new Notices { Accept = false };
        await line.ArrangeBlockedDeactivationAsync();
        var opening = Assert.Single(line.Notices.Items);
        line.Notices = new Notices();
        var worker = line.Worker();
        await worker.AcknowledgeNoticeAsync(Scope, opening.NoticeId, new Proof(), TestCancellationToken);
        line.Clock.Advance(TimeSpan.FromMinutes(5));

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            ScimIncidentStage.Escalated,
            Assert.Single(line.Notices.Items)
                .Stage);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TwoWorkersAtTheEscalation_SendOneEscalation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();
        line.Clock.Advance(TimeSpan.FromMinutes(5));

        // Act
        await Task.WhenAll(
            line
                .Worker(line.Open())
                .DispatchAsync(TestCancellationToken),
            line
                .Worker(line.Open())
                .DispatchAsync(TestCancellationToken));

        // Assert
        Assert.Equal([0, 5], ScheduledMinutes(line));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OpeningNoticeRefusedUntilTheEscalation_SendsTheOpeningFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        line.Notices = new Notices { Accept = false };
        await line.ArrangeBlockedDeactivationAsync();
        line.Clock.Advance(TimeSpan.FromMinutes(5));
        line.Notices = new Notices();

        // Act
        await line.DispatchRepeatedlyAsync(2);

        // Assert
        Assert.Equal(
            [ScimIncidentStage.Opened, ScimIncidentStage.Escalated],
            line
                .Notices
                .Items
                .Select(notice => notice.Stage)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_WorkerOfTheEarlierPolicyDuringAnIncident_SendsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();
        var earlier = line.Worker(line.Open());
        await ChangePolicyAsync(line, line.Options with { PolicyRevision = "2" });
        line.Clock.Advance(line.Options.Escalation);

        // Act
        var progress = await earlier.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.Equal([0], ScheduledMinutes(line));
        Assert.Null((await line.ReadRecoveryAsync()).Finished);
    }

    private static async Task DispatchEveryMinuteAsync(
        DeliveryLine line,
        int minutes
    )
    {
        var worker = line.Worker();
        for (var minute = 1; minute <= minutes; minute++)
        {
            line.Clock.Advance(TimeSpan.FromMinutes(1));
            await worker.DispatchAsync(TestCancellationToken);
        }
    }

    /// <summary>Returns the scheduled minute of each sent notice after the detection.</summary>
    private static double[] ScheduledMinutes(
        DeliveryLine line
    ) => line
        .Notices
        .Items
        .Select(notice => (notice.Scheduled - notice.FirstDetected).TotalMinutes)
        .ToArray();
}
