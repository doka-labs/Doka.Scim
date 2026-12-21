using System.Collections.Immutable;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly ScimPushPolicy s_terminationPolicy = new("install", "endpoint", "r1");

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Terminate_EventNeverAttempted_ReturnsFalse(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, _, _) = await ArrangeTerminationAsync(host, 0, cancellationToken);

        // Act
        var ended = await EndAsync(host, id, cancellationToken);

        // Assert
        Assert.False(ended);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Terminate_EventWithALeasedAttempt_ReturnsFalse(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, feed, _) = await ArrangeTerminationAsync(host, 1, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(feed, s_terminationPolicy, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(2));
        var ended = await EndAsync(host, id, cancellationToken);

        // Assert
        Assert.NotNull(attempt);
        Assert.False(ended);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Terminate_EventAfterItsAttemptFinished_ReturnsTrue(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, _, _) = await ArrangeTerminationAsync(host, 4, cancellationToken);

        // Act
        var ended = await EndAsync(host, id, cancellationToken);

        // Assert
        Assert.True(ended);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Terminate_EventAlreadyEnded_ReturnsFalseAndRetainsOnlyTheDecision(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, feed, _) = await ArrangeTerminationAsync(host, 5, cancellationToken);

        // Act
        var again = await EndAsync(host, id, cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);
        var deliverable = await host.Sets.DeliverAsync(feed, 5, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        var attempt = await host.Pushes.BeginAsync(feed, s_terminationPolicy, cancellationToken);
        var incoming = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);
        var ended = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.False(again);
        Assert.Null(original);
        Assert.Empty(deliverable.Items);
        Assert.Null(attempt);
        Assert.Null(incoming);
        Assert.NotNull(ended);
        Assert.Equal("agreement-r2", ended.TerminationRevision);
        Assert.NotNull(ended.Ended);
        Assert.Null(ended.Acknowledged);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Confirm_LateReceiptForAnEndedEvent_RecordsItWithoutReopeningTheDelivery(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, feed, ended) = await ArrangeTerminationAsync(host, 6, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(89));

        // Act
        await host.Sets.ConfirmAsync(
            feed,
            new ScimSetPoll(0, true, [id], ImmutableDictionary<string, string>.Empty),
            cancellationToken);

        var late = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.NotNull(late);
        Assert.NotNull(late.LateAcknowledged);
        Assert.Equal(
            Arranged(ended)
                .Ended,
            late.Ended);

        Assert.Null(late.Acknowledged);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Evidence_EndedEventPastTheDecisionRetention_ReturnsNull(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, _, _) = await ArrangeTerminationAsync(host, 7, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(2));

        // Act
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.Null(evidence);
    }

    private static Task<bool> EndAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    ) => host.Feeds.TerminateAsync(
        host.Actor,
        "account",
        id,
        (_, _, _) => Task.FromResult<ScimSetTermination?>(
            new ScimSetTermination(id, "agreement-r2", "retirement", "reconcile", TimeSpan.FromDays(1))),
        cancellationToken);

    private static async Task<(string Id, ScimSetFeed Feed, ScimSetEvidence? Ended)> ArrangeTerminationAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Terminate, cancellationToken)).Feed;
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        if (steps < 1)
        {
            return (id, feed, null);
        }

        Arranged(!await EndAsync(host, id, cancellationToken), "the fresh event cannot be ended");
        if (steps < 2)
        {
            return (id, feed, null);
        }

        var attempt = Arranged(await host.Pushes.BeginAsync(feed, s_terminationPolicy, cancellationToken));
        host.Clock.Advance(TimeSpan.FromDays(2));
        Arranged(!await EndAsync(host, id, cancellationToken), "the leased event cannot be ended");
        await host.Pushes.FinishAsync(
            feed,
            s_terminationPolicy,
            attempt,
            ScimPushResult.Transient,
            null,
            cancellationToken);

        if (steps < 5)
        {
            return (id, feed, null);
        }

        Arranged(await EndAsync(host, id, cancellationToken), "the event was ended");
        if (steps < 6)
        {
            return (id, feed, null);
        }

        Arranged(!await EndAsync(host, id, cancellationToken), "the ended event cannot be ended again");
        var ended = Arranged(await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken));
        if (steps < 7)
        {
            return (id, feed, ended);
        }

        host.Clock.Advance(TimeSpan.FromDays(89));
        await host.Sets.ConfirmAsync(
            feed,
            new ScimSetPoll(0, true, [id], ImmutableDictionary<string, string>.Empty),
            cancellationToken);

        return (id, feed, ended);
    }
}
