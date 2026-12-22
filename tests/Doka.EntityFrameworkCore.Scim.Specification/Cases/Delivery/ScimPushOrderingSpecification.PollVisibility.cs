using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A poll page orders only the events its receiver can see, and signals more events only when further eligible
/// events exist beyond the page.
/// </summary>
public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PollAsync_LaterEventAfterAnEventOfAnOlderDisclosureRevision_ReturnsTheLaterEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        var current = ScimPushOrderingValues.PushLab.Current;
        var earlier = ScimPushOrderingValues.PushLab.Feed;
        await StageOnAsync(lab.Store, earlier, "old-revision", "/Users/5", cancellationToken);
        await StageOnAsync(lab.Store, current, "new-revision", "/Users/5", cancellationToken);

        // Act
        var page = await PollViewAsync(lab.Store, current, null, 10, cancellationToken);

        // Assert
        Assert.Equal(["new-revision"], page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_LaterEventAfterAnEventTheReceiverCannotOpen_ReturnsTheLaterEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await StageOnAsync(lab.Store, feed, "withheld", "/Users/6", cancellationToken);
        await StageOnAsync(lab.Store, feed, "visible", "/Users/6", cancellationToken);
        await StageOnAsync(lab.Store, feed, "tail", "/Devices/9", cancellationToken);

        // Act
        var page = await PollViewAsync(lab.Store, feed, "withheld", 10, cancellationToken);

        // Assert
        Assert.Contains("visible", page.Sets.Keys);
        Assert.DoesNotContain("withheld", page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_EventTheReceiverCannotOpenBetweenTwoVisibleEvents_HoldsTheLaterVisibleEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await StageOnAsync(lab.Store, feed, "first-visible", "/Users/8", cancellationToken);
        await StageOnAsync(lab.Store, feed, "withheld", "/Users/8", cancellationToken);
        await StageOnAsync(lab.Store, feed, "second-visible", "/Users/8", cancellationToken);

        // Act
        var page = await PollViewAsync(lab.Store, feed, "withheld", 10, cancellationToken);

        // Assert
        Assert.Contains("first-visible", page.Sets.Keys);
        Assert.DoesNotContain("second-visible", page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_DependentEventWhileAnotherEventIsUnseen_StillWithholdsTheDependentEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);

        // Act
        var page = await PollViewAsync(
            lab.Store,
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Independent.Id,
            10,
            cancellationToken);

        // Assert
        Assert.Equal([ScimPushOrderingValues.PushLab.First.Id], page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_DependentEventWhosePrerequisiteTheReceiverCannotOpen_ReturnsTheDependentEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);

        // Act
        var page = await PollViewAsync(
            lab.Store,
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.First.Id,
            10,
            cancellationToken);

        // Assert
        Assert.Contains(ScimPushOrderingValues.PushLab.Dependent.Id, page.Sets.Keys);
        Assert.DoesNotContain(ScimPushOrderingValues.PushLab.First.Id, page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_DependentEventWhosePrerequisiteHasAnOlderDisclosureRevision_ReturnsTheDependentEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        var current = ScimPushOrderingValues.PushLab.Current;
        await StageItemAsync(
            lab.Store,
            ScimPushOrderingValues.PushLab.Feed,
            new ScimSetItem("old-create", [5], SubjectUri: "/Users/40") { CreatedResource = "40" },
            cancellationToken);

        await StageItemAsync(lab.Store, current, DependentOn("new-group", "/Groups/41", "40"), cancellationToken);

        // Act
        var page = await PollViewAsync(lab.Store, current, null, 10, cancellationToken);

        // Assert
        Assert.Equal(["new-group"], page.Sets.Keys);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_DependentEventWhosePrerequisiteIsNotPublished_WithholdsTheDependentEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        var current = ScimPushOrderingValues.PushLab.Current;
        await StageItemAsync(lab.Store, current, DependentOn("waiting-group", "/Groups/42", "77"), cancellationToken);

        // Act
        var page = await PollViewAsync(lab.Store, current, null, 10, cancellationToken);

        // Assert
        Assert.Empty(page.Sets);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_FurtherEligibleEventBeyondMaxEvents_SignalsMoreAvailable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);

        // Act
        var page = await PollViewAsync(lab.Store, ScimPushOrderingValues.PushLab.Feed, null, 1, cancellationToken);

        // Assert
        Assert.Single(page.Sets);
        Assert.True(page.MoreAvailable);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_OnlyHeldEventsBeyondThePage_SignalsNoMoreAvailable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);

        // Act
        var page = await PollViewAsync(lab.Store, ScimPushOrderingValues.PushLab.Feed, null, 2, cancellationToken);

        // Assert
        Assert.Equal(2, page.Sets.Count);
        Assert.False(page.MoreAvailable);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_OnlyUnseenEventsBeyondThePage_SignalsNoMoreAvailable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);

        // Act
        var page = await PollViewAsync(
            lab.Store,
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Independent.Id,
            1,
            cancellationToken);

        // Assert
        Assert.Single(page.Sets);
        Assert.False(page.MoreAvailable);
    }

    private static Task StageOnAsync(
        IScimSetStore store,
        ScimSetFeed feed,
        string id,
        string subject,
        CancellationToken cancellationToken
    ) => store.StageAsync(
        feed,
        false,
        new ScimSetItem(id, [5], SubjectUri: subject),
        PushLab.Digest,
        cancellationToken);

    private static Task StageItemAsync(
        IScimSetStore store,
        ScimSetFeed feed,
        ScimSetItem item,
        CancellationToken cancellationToken
    ) => store.StageAsync(feed, false, item, PushLab.Digest, cancellationToken);

    private static ScimSetItem DependentOn(
        string id,
        string subject,
        string resource
    ) => new(id, [7], SubjectUri: subject)
    {
        Prerequisites = new ScimPushPrerequisites { Resources = [resource] },
    };

    /// <summary>Polls the feed as a receiver that cannot open the event with the given id.</summary>
    private static Task<ScimSetPollPage> PollViewAsync(
        IScimSetStore store,
        ScimSetFeed feed,
        string? unseen,
        int maximum,
        CancellationToken cancellationToken
    ) => store.PollAsync(
        feed,
        ScimSetPoll.Read("{}"u8.ToArray()),
        maximum,
        IScimSetStore.DefaultMaximumBytes,
        item => item.Id == unseen
            ? null
            : item.Id,
        cancellationToken);
}
