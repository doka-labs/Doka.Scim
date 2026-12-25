using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    private static ScimSetTransportOptions Lifetimes => ScimPushOrderingValues.Lifetimes;

    [Theory]
    [DatabaseLines]
    public async Task ReadRetentionAsync_AcknowledgedOriginalPastTheWindow_ReportsItUntilThePurge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("event", "1", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Confirmed);
        var due = lab.Clock.GetUtcNow() + Lifetimes.RecoveryWindow;
        lab.Clock.Advance(TimeSpan.FromDays(3));

        // Act
        var before = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);
        await lab.Sets.PurgeAsync(Lifetimes.RecoveryWindow, 10, cancellationToken);
        var after = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);

        // Assert
        Assert.Equal((1, due), (before.Originals, before.OldestOriginalDue));
        Assert.Equal(new ScimSetRetentionStatus(0, null, 0, null, 0, null), after);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadRetentionAsync_ReleasedReceivedOriginalPastTheHold_ReportsItUntilTheCleanup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.ProcessReceivedAsync(feed, "released", "replayed");
        await lab.ProcessReceivedAsync(feed, "unreleased", null);
        var due = lab.Clock.GetUtcNow() + Lifetimes.ReceiverHold;
        lab.Clock.Advance(TimeSpan.FromDays(1));

        // Act
        var before = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);
        await lab.History.CleanAsync(Lifetimes.ReceiverHold, Lifetimes.HistoryLifetime, 10, cancellationToken);
        var after = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);

        // Assert
        Assert.Equal((1, due), (before.ReceivedOriginals, before.OldestReceivedOriginalDue));
        Assert.Equal(new ScimSetRetentionStatus(0, null, 0, null, 0, null), after);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadRetentionAsync_EvidencePastTheHistoryLifetime_ReportsItUntilTheCleanup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("event", "1", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Confirmed);
        var due = lab.Clock.GetUtcNow() + Lifetimes.HistoryLifetime;
        lab.Clock.Advance(TimeSpan.FromDays(11));
        await lab.Sets.PurgeAsync(Lifetimes.RecoveryWindow, 10, cancellationToken);

        // Act
        var before = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);
        await lab.History.CleanAsync(Lifetimes.ReceiverHold, Lifetimes.HistoryLifetime, 10, cancellationToken);
        var after = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);

        // Assert
        Assert.Equal((1, due), (before.Evidence, before.OldestEvidenceDue));
        Assert.Equal(new ScimSetRetentionStatus(0, null, 0, null, 0, null), after);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadRetentionAsync_WithoutAFeed_CountsEveryFeedOfTheStore(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var other = feed with { FeedId = "other" };
        await lab.PublishAsync(feed, ("event", "1", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Confirmed);
        await lab.PublishAsync(other, ("event", "1", [1]));
        await lab.PushAsync(other, Wide, ScimPushResult.Confirmed);
        lab.Clock.Advance(Lifetimes.RecoveryWindow);

        // Act
        var one = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);
        var all = await lab.Inspection.ReadRetentionAsync(null, Lifetimes, cancellationToken);

        // Assert
        Assert.Equal((1, 2), (one.Originals, all.Originals));
    }

    // WHY: The due time follows from the stored anchor and the current lifetime, so a changed lifetime applies to the
    // events that are already stored.
    [Theory]
    [DatabaseLines(1, false)]
    [DatabaseLines(5, true)]
    public async Task PurgeAsync_RecoveryWindowChangedAfterTheAcknowledgment_AppliesTheCurrentWindow(
        int databaseLevel,
        int efLevel,
        int windowDays,
        bool recoverable
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("event", "1", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Confirmed);
        lab.Clock.Advance(TimeSpan.FromDays(3));

        // Act
        await lab.Sets.PurgeAsync(TimeSpan.FromDays(windowDays), 10, cancellationToken);

        // Assert
        var original = await lab.Sets.RecoverAsync(
            feed,
            false,
            "event",
            TimeSpan.FromDays(windowDays),
            cancellationToken);

        Assert.Equal(recoverable, original is not null);
    }

    [Theory]
    [DatabaseLines(1, false)]
    [DatabaseLines(5, true)]
    public async Task CleanAsync_ReceiverHoldChangedAfterTheRelease_AppliesTheCurrentHold(
        int databaseLevel,
        int efLevel,
        int holdDays,
        bool present
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.ProcessReceivedAsync(feed, "event", "replayed");
        lab.Clock.Advance(TimeSpan.FromDays(3));

        // Act
        await lab.History.CleanAsync(TimeSpan.FromDays(holdDays), Lifetimes.HistoryLifetime, 10, cancellationToken);

        // Assert
        var evidence = await lab.History.EvidenceAsync(
            feed,
            true,
            "event",
            Lifetimes.HistoryLifetime,
            cancellationToken);

        Assert.Equal(present, evidence?.OriginalPresent);
    }

    [Theory]
    [DatabaseLines("acknowledged", 1, false)]
    [DatabaseLines("acknowledged", 5, true)]
    [DatabaseLines("ended", 1, false)]
    [DatabaseLines("ended", 5, true)]
    [DatabaseLines("processed", 1, false)]
    [DatabaseLines("processed", 5, true)]
    public async Task CleanAsync_HistoryLifetimeChangedAfterTheEventClosed_AppliesTheCurrentLifetime(
        int databaseLevel,
        int efLevel,
        string closed,
        int lifetimeDays,
        bool readable
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await CloseAsync(lab, feed, closed, cancellationToken);
        lab.Clock.Advance(TimeSpan.FromDays(3));
        await lab.Sets.PurgeAsync(TimeSpan.Zero, 10, cancellationToken);

        // Act
        await lab.History.CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(lifetimeDays), 10, cancellationToken);

        // Assert
        var evidence = await lab.History.EvidenceAsync(
            feed,
            closed == "processed",
            "event",
            TimeSpan.FromDays(365),
            cancellationToken);

        Assert.Equal(readable, evidence is not null);
    }

    // WHY: An acknowledgment that repeats after a lost answer must not restart the recovery window.
    [Theory]
    [DatabaseLines]
    public async Task ConfirmAsync_RepeatedAcknowledgment_KeepsTheAnchorOfTheRecoveryWindow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var acknowledgment = ScimSetPoll.Read("{\"ack\":[\"event\"]}"u8.ToArray());
        await lab.PublishAsync(feed, ("event", "1", [1]));
        await PollFeedAsync(lab.Sets, "{}", 1, cancellationToken);
        await lab.Sets.ConfirmAsync(feed, acknowledgment, cancellationToken);
        lab.Clock.Advance(TimeSpan.FromDays(1.5));

        // Act
        await lab.Sets.ConfirmAsync(feed, acknowledgment, cancellationToken);

        // Assert
        lab.Clock.Advance(TimeSpan.FromDays(0.5));
        var status = await lab.Inspection.ReadRetentionAsync(feed, Lifetimes, cancellationToken);
        Assert.Equal((1, lab.Clock.GetUtcNow()), (status.Originals, status.OldestOriginalDue));
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_NewIncarnationOfTheFeed_InheritsNoEventAndNoDecision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var recreated = feed with { Incarnation = "two" };
        await CloseAsync(lab, feed, "ended", cancellationToken);
        await lab.PublishAsync(recreated, ("event", "1", [2]));

        // Act
        var original = await lab.Sets.RecoverAsync(
            recreated,
            false,
            "event",
            Lifetimes.RecoveryWindow,
            cancellationToken);

        // Assert
        var evidence = await lab.History.EvidenceAsync(
            recreated,
            false,
            "event",
            Lifetimes.HistoryLifetime,
            cancellationToken);

        Assert.Equal([2], original?.ProtectedToken);
        Assert.NotNull(evidence);
        Assert.Null(evidence.Ended);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_RacingARecovery_ReturnsTheWholeOriginalOrNone(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await ArrangeAcknowledgedAsync(race.Arrangement.ServiceProvider, feed, item, cancellationToken);

        // Act
        var (_, recovered) = await race.RunAsync(
            purging => purging
                .GetRequiredService<IScimSetStore>()
                .PurgeAsync(TimeSpan.Zero, 10, cancellationToken),
            recovering => recovering
                .GetRequiredService<IScimSetStore>()
                .RecoverAsync(feed, false, item.Id, TimeSpan.FromDays(1), cancellationToken));

        // Assert
        Assert.Null(
            await race
                .Arrangement
                .ServiceProvider
                .GetRequiredService<IScimSetStore>()
                .RecoverAsync(feed, false, item.Id, TimeSpan.FromDays(1), cancellationToken));

        if (recovered is not null)
        {
            Assert.Equal(item.ProtectedToken, recovered.ProtectedToken);
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_RacingTheAcknowledgment_KeepsTheOriginalForTheRecoveryWindow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var services = race.Arrangement.ServiceProvider;
        var store = services.GetRequiredService<IScimSetStore>();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await store.StageAsync(feed, false, item, PushLab.Digest, cancellationToken);
        await PollFeedAsync(store, "{}", 1, cancellationToken);
        var acknowledgment = ScimSetPoll.Read(JsonSerializer.SerializeToUtf8Bytes(new { ack = new[] { item.Id } }));

        // Act
        await race.RunAsync(
            confirming => Completed(
                confirming
                    .GetRequiredService<IScimSetStore>()
                    .ConfirmAsync(feed, acknowledgment, cancellationToken)),
            purging => purging
                .GetRequiredService<IScimSetStore>()
                .PurgeAsync(TimeSpan.FromDays(1), 10, cancellationToken));

        // Assert
        var evidence = await services
            .GetRequiredService<IScimSetProcessingStore>()
            .EvidenceAsync(feed, false, item.Id, TimeSpan.FromDays(1), cancellationToken);

        Assert.Equal((true, true), (evidence?.Acknowledged is not null, evidence?.OriginalPresent));
    }

    [Theory]
    [DatabaseLines]
    public async Task CleanAsync_RacingALateAcknowledgment_NeverTurnsTheEndIntoAnAcknowledgment(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var services = race.Arrangement.ServiceProvider;
        var store = services.GetRequiredService<IScimSetStore>();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await store.StageAsync(feed, false, item, PushLab.Digest, cancellationToken);
        await PollFeedAsync(store, "{}", 1, cancellationToken);
        await services
            .GetRequiredService<IScimSetTerminationStore>()
            .EndAsync(feed, Termination(item), cancellationToken);

        var acknowledgment = ScimSetPoll.Read(JsonSerializer.SerializeToUtf8Bytes(new { ack = new[] { item.Id } }));

        // Act
        await race.RunAsync(
            confirming => Completed(
                confirming
                    .GetRequiredService<IScimSetStore>()
                    .ConfirmAsync(feed, acknowledgment, cancellationToken)),
            cleaning => Completed(
                cleaning
                    .GetRequiredService<IScimSetProcessingStore>()
                    .CleanAsync(TimeSpan.Zero, TimeSpan.FromTicks(1), 10, cancellationToken)));

        // Assert
        var row = await services
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        Assert.Equal((true, null, true), (row.Ended is not null, row.Acknowledged, row.HistoryRemoved));
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_TwoParallelPurgers_RemoveTheOriginalAndKeepTheEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var services = race.Arrangement.ServiceProvider;
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await ArrangeAcknowledgedAsync(services, feed, item, cancellationToken);

        // Act
        await race.RunAsync(
            first => first
                .GetRequiredService<IScimSetStore>()
                .PurgeAsync(TimeSpan.Zero, 10, cancellationToken),
            second => second
                .GetRequiredService<IScimSetStore>()
                .PurgeAsync(TimeSpan.Zero, 10, cancellationToken));

        // Assert
        var evidence = await services
            .GetRequiredService<IScimSetProcessingStore>()
            .EvidenceAsync(feed, false, item.Id, TimeSpan.FromDays(1), cancellationToken);

        Assert.Equal((true, false), (evidence?.Acknowledged is not null, evidence?.OriginalPresent));
    }

    /// <summary>Stores the event of the feed and closes it in the given way.</summary>
    private static async Task CloseAsync(
        InspectionLab lab,
        ScimSetFeed feed,
        string closed,
        CancellationToken cancellationToken
    )
    {
        if (closed == "processed")
        {
            await lab.ProcessReceivedAsync(feed, "event", "replayed");

            return;
        }

        await lab.PublishAsync(feed, ("event", "1", [1]));
        if (closed == "acknowledged")
        {
            await lab.PushAsync(feed, Wide, ScimPushResult.Confirmed);
        }
        else
        {
            await lab.History.EndAsync(
                feed,
                new ScimSetTermination("event", "contract", "verified", "reconcile"),
                cancellationToken);
        }
    }

    private static async Task ArrangeAcknowledgedAsync(
        IServiceProvider services,
        ScimSetFeed feed,
        ScimSetItem item,
        CancellationToken cancellationToken
    )
    {
        var store = services.GetRequiredService<IScimSetStore>();
        await store.StageAsync(feed, false, item, PushLab.Digest, cancellationToken);
        await PollFeedAsync(store, "{}", 1, cancellationToken);
        await store.ConfirmAsync(
            feed,
            ScimSetPoll.Read(JsonSerializer.SerializeToUtf8Bytes(new { ack = new[] { item.Id } })),
            cancellationToken);
    }
}
