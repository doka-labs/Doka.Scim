using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    private static ScimPushPolicy Wide => ScimPushOrderingValues.Wide;

    [Theory]
    [DatabaseLines]
    public async Task ReadBacklogAsync_FeedWithoutEvents_ReturnsNoOpenEventAndNoAge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);

        // Act
        var backlog = await lab.Inspection.ReadBacklogAsync(
            ScimPushOrderingValues.PushLab.Feed,
            false,
            cancellationToken);

        // Assert
        Assert.Equal(
            new ScimSetBacklog(
                0,
                0,
                0,
                0,
                0,
                0,
                null),
            backlog);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadBacklogAsync_EventsInEveryState_CountsEachEventOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("confirmed", "1", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Confirmed);
        await lab.PublishAsync(feed, ("ended", "2", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Blocked);
        await lab.History.EndAsync(
            feed,
            new ScimSetTermination("ended", "contract", "verified", "reconcile"),
            cancellationToken);

        await lab.PublishAsync(feed, ("stopped", "3", [1]), ("held", "3", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Blocked);
        await lab.PublishAsync(feed, ("leased", "4", [1]));
        await lab.BeginAsync(feed, Wide);
        await lab.PublishAsync(feed, ("blocked", "5", null), ("waiting", "6", [1]));
        lab.Clock.Advance(TimeSpan.FromMinutes(7));

        // Act
        var backlog = await lab.Inspection.ReadBacklogAsync(feed, false, cancellationToken);

        // Assert
        Assert.Equal(
            new ScimSetBacklog(
                1,
                1,
                1,
                1,
                1,
                1,
                TimeSpan.FromMinutes(7)),
            backlog);

        Assert.Equal(5, backlog.Open);
    }

    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(true, 1)]
    public async Task ReadBacklogAsync_AnotherSubjectBehindAStoppedDelivery_IsHeldOnASerializedFeed(
        int databaseLevel,
        int efLevel,
        bool serialized,
        int held
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("stopped", "1", [1]), ("other", "2", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Blocked);

        // Act
        var backlog = await lab.Inspection.ReadBacklogAsync(feed, serialized, cancellationToken);

        // Assert
        Assert.Equal(held, backlog.Held);
    }

    [Theory]
    [DatabaseLines]
    public async Task ListHeldAsync_BlockedPublicationWithFollowers_NamesTheBlockAndTheEventsBehindIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(
            feed,
            ("blocked", "1", null),
            ("first-follower", "1", [1]),
            ("other", "2", [1]),
            ("second-follower", "1", [1]));

        await lab.PushAsync(feed, Wide, ScimPushResult.Confirmed);

        // Act
        var held = await lab.Inspection.ListHeldAsync(feed, false, 10, null, cancellationToken);

        // Assert
        Assert.Equal(
            [
                ("blocked", ScimSetHold.BlockedPublication, "unrepresentable", 2),
                ("first-follower", ScimSetHold.Predecessor, null, 1),
                ("second-follower", ScimSetHold.Predecessor, null, 0),
            ],
            held
                .Select(item => (item.Id, item.Hold, item.Reason, item.Followers))
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task ListHeldAsync_StoppedDelivery_NamesItsAttemptsAndOutcome(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("stopped", "1", [1]));
        await lab.PushAsync(feed, Wide, ScimPushResult.Blocked);

        // Act
        var held = await lab.Inspection.ListHeldAsync(feed, false, 10, null, cancellationToken);

        // Assert
        var stopped = Assert.Single(held);
        Assert.Equal(
            ("stopped", "/Users/1", ScimSetHold.StoppedDelivery, 1, ScimPushResult.Blocked),
            (stopped.Id, stopped.SubjectUri, stopped.Hold, stopped.Attempts, stopped.Outcome));
    }

    [Theory]
    [DatabaseLines]
    public async Task ListHeldAsync_PagesOfOne_ContinuesAfterTheGivenOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("blocked", "1", null), ("follower", "1", [1]));
        await lab.Pushes.BeginAsync(feed, Wide, cancellationToken);
        var first = await lab.Inspection.ListHeldAsync(feed, false, 1, null, cancellationToken);

        // Act
        var second = await lab.Inspection.ListHeldAsync(feed, false, 1, first[0].Order, cancellationToken);

        // Assert
        Assert.Equal(["blocked"], first.Select(item => item.Id));
        Assert.Equal(["follower"], second.Select(item => item.Id));
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_LaterEventOfASubjectWithABlockedPublication_LeasesOnlyTheOtherSubject(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("blocked", "1", null), ("after-block", "1", [1]), ("other", "2", [1]));

        // Act
        var first = await lab.Pushes.BeginAsync(feed, Wide, cancellationToken);
        var second = await lab.Pushes.BeginAsync(feed, Wide, cancellationToken);

        // Assert
        Assert.Equal(["other", null], new[] { first?.Item.Id, second?.Item.Id });
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadCapacityAsync_FeedsOfOneReceiverAtTheLimit_ReportsTheSlotsAndTheWaitingEvents(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var second = feed with { FeedId = "second" };
        var policy = ScimPushOrderingValues.PushLab.Policy with { InstallationLimit = 2 };
        var elsewhere = policy with { ReceiverCapacityId = "elsewhere" };
        await lab.PublishAsync(feed, ("leased", "1", [1]));
        await lab.BeginAsync(feed, policy);
        await lab.PublishAsync(second, ("waiting", "1", [1]));
        await lab.Pushes.BeginAsync(second, policy, cancellationToken);
        await lab.PublishAsync(feed with { FeedId = "third" }, ("leased", "1", [1]));
        await lab.BeginAsync(feed with { FeedId = "third" }, elsewhere);
        lab.Clock.Advance(TimeSpan.FromSeconds(10));

        // Act
        var capacity = await lab.Inspection.ReadCapacityAsync(policy, [feed, second], cancellationToken);

        // Assert
        Assert.Equal(
            new ScimPushCapacity(
                2,
                0,
                2,
                1,
                0,
                1,
                1,
                TimeSpan.FromSeconds(10)),
            capacity);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadCapacityAsync_AttemptPastItsDeadline_ReportsTheSlotAsExpired(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("leased", "1", [1]));
        await lab.BeginAsync(feed, Wide);
        lab.Clock.Advance(Wide.AttemptTimeout);

        // Act
        var capacity = await lab.Inspection.ReadCapacityAsync(Wide, [feed], cancellationToken);

        // Assert
        Assert.Equal(
            (1, 1, 1, 1, 0, null),
            (capacity.InstallationOccupied, capacity.InstallationExpired, capacity.ReceiverOccupied,
                capacity.ReceiverExpired, capacity.Waiting, capacity.OldestWait));
    }

    [Theory]
    [DatabaseLines(1, 4)]
    [DatabaseLines(4, 1)]
    public async Task BeginAsync_LimitLoweredBelowTheOccupancy_StartsNoAttemptUntilTheOccupancyFallsBelowIt(
        int databaseLevel,
        int efLevel,
        int receiverLimit,
        int installationLimit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var lowered = Wide with
        {
            Revision = "lowered",
            ReceiverLimit = receiverLimit,
            InstallationLimit = installationLimit,
        };

        await lab.PublishAsync(feed, ("first", "1", [1]), ("second", "2", [1]), ("third", "3", [1]));
        var first = await lab.BeginAsync(feed, Wide);
        var second = await lab.BeginAsync(feed, Wide);

        // Act
        var above = await lab.Pushes.BeginAsync(feed, lowered, cancellationToken);
        await lab.Pushes.FinishAsync(feed, lowered, first, ScimPushResult.Confirmed, null, cancellationToken);
        var at = await lab.Pushes.BeginAsync(feed, lowered, cancellationToken);
        await lab.Pushes.FinishAsync(feed, lowered, second, ScimPushResult.Confirmed, null, cancellationToken);
        var below = await lab.Pushes.BeginAsync(feed, lowered, cancellationToken);

        // Assert
        Assert.Equal([null, null, "third"], new[] { above?.Item.Id, at?.Item.Id, below?.Item.Id });
    }
}
