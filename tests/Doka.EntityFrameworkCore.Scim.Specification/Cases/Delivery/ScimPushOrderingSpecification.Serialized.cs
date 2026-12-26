using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A feed whose receiver needs every event in order, also events of independent subjects.</summary>
public abstract partial class ScimPushOrderingSpecification<TServer>
{
    private static ScimPushPolicy Serialized => Wide with { SerializeFeed = true };

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_OtherSubjectBehindARunningDeliveryOfASerializedFeed_WaitsForTheConfirmation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("first", "1", [1]), ("other", "2", [1]));
        var running = await lab.BeginAsync(feed, Serialized);

        // Act
        var early = await lab.Pushes.BeginAsync(feed, Serialized, cancellationToken);

        // Assert
        Assert.Null(early);
        await lab.Pushes.FinishAsync(feed, Serialized, running, ScimPushResult.Confirmed, null, cancellationToken);

        Assert.Equal("other", (await lab.BeginAsync(feed, Serialized)).Item.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_OtherSubjectBehindABlockedDeliveryOfASerializedFeed_NamesTheHold(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("blocked", "1", [1]), ("other", "2", [1]));
        await lab.PushAsync(feed, Serialized, ScimPushResult.Blocked);

        // Act
        var state = await lab.Pushes.InspectAsync(feed, "other", cancellationToken);
        var held = await lab.Inspection.ListHeldAsync(feed, true, 10, null, cancellationToken);

        // Assert
        Assert.Equal((0, false), (state?.Attempts, state?.Blocked));
        Assert.Equal(["blocked", "other"], held.Select(item => item.Id));
        Assert.Equal(ScimSetHold.Predecessor, held[1].Hold);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_SerializationSwitchedOffBehindABlockedDelivery_StartsTheOtherSubject(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("blocked", "1", [1]), ("other", "2", [1]));
        await lab.PushAsync(feed, Serialized, ScimPushResult.Blocked);
        var held = await lab.Pushes.BeginAsync(feed, Serialized, cancellationToken);

        // Act
        var started = await lab.Pushes.BeginAsync(feed, Wide, cancellationToken);

        // Assert
        Assert.Null(held);
        Assert.Equal("other", started?.Item.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_SerializationSwitchedOnDuringADelivery_HoldsTheRemainingSubjects(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await InspectionLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await lab.PublishAsync(feed, ("first", "1", [1]), ("other", "2", [1]), ("last", "3", [1]));
        await lab.BeginAsync(feed, Wide);
        await lab.BeginAsync(feed, Wide);

        // Act
        var started = await lab.Pushes.BeginAsync(feed, Serialized, cancellationToken);

        // Assert
        Assert.Null(started);
    }
}
