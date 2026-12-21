namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PostPoll_ZeroEventsWhileEligibleAndIneligibleOriginalsWait_ReturnsNoSetAndSignalsMoreAvailable(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        await ArrangeMixedEligibilityAsync(host, 0, cancellationToken);

        // Act
        var hint = await PollAsync(host, 0, [], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, hint.Status);
        Assert.Empty(
            Assert
                .IsType<JsonNode>(hint.Body["sets"], exactMatch: false)
                .AsObject());

        Assert.True(
            Assert
                .IsType<JsonNode>(hint.Body["moreAvailable"], exactMatch: false)
                .GetValue<bool>());
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PostPoll_AcknowledgingEventsBeforeTheirDelivery_ReturnsOnlyTheEligibleOriginal(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var events = await ArrangeMixedEligibilityAsync(host, 1, cancellationToken);

        // Act
        var page = await PollAsync(host, 1, [events.Withheld, events.Damaged, events.Allowed], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.Status);
        var only = Assert.Single(
            Assert
                .IsType<JsonNode>(page.Body["sets"], exactMatch: false)
                .AsObject());

        Assert.Equal(events.Allowed, only.Key);
        Assert.Equal(
            events.AllowedToken,
            Assert
                .IsType<JsonNode>(only.Value, exactMatch: false)
                .GetValue<string>());

        Assert.False(
            page
                .Body["moreAvailable"]
                ?.GetValue<bool>()
            ?? false);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PostPoll_RepeatedWithoutAcknowledgment_ReturnsTheEligibleOriginalAgain(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var events = await ArrangeMixedEligibilityAsync(host, 2, cancellationToken);

        // Act
        var repeat = await PollAsync(host, 1, [], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeat.Status);
        Assert.Equal(
            events.AllowedToken,
            Assert
                .IsType<JsonNode>(
                    Assert.Single(
                            Assert
                                .IsType<JsonNode>(repeat.Body["sets"], exactMatch: false)
                                .AsObject())
                        .Value,
                    exactMatch: false)
                .GetValue<string>());
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PostPoll_AcknowledgingDeliveredAndUndeliveredEvents_AcknowledgesOnlyTheDeliveredEvent(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var events = await ArrangeMixedEligibilityAsync(host, 3, cancellationToken);

        // Act
        var done = await PollAsync(host, 1, [events.Withheld, events.Damaged, events.Allowed], cancellationToken);
        List<ScimSetEvidence?> undelivered = [];
        foreach (var id in new[] { events.Withheld, events.Damaged })
        {
            undelivered.Add(await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken));
        }

        var delivered = await host.Feeds.EvidenceAsync(host.Actor, "account", false, events.Allowed, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, done.Status);
        Assert.Empty(
            Assert
                .IsType<JsonNode>(done.Body["sets"], exactMatch: false)
                .AsObject());

        Assert.False(
            done
                .Body["moreAvailable"]
                ?.GetValue<bool>()
            ?? false);

        Assert.All(
            undelivered,
            evidence =>
            {
                Assert.True(
                    Assert.IsType<ScimSetEvidence>(evidence, exactMatch: false)
                        .OriginalPresent);

                Assert.Null(evidence.Acknowledged);
            });

        Assert.NotNull(
            Assert.IsType<ScimSetEvidence>(delivered, exactMatch: false)
                .Acknowledged);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PostPoll_DisclosureOfTheWithheldOriginalRestored_ReturnsThatOriginal(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var events = await ArrangeMixedEligibilityAsync(host, 4, cancellationToken);
        host.Authority.DisclosureRevision = null;

        // Act
        var restored = await PollAsync(host, 1, [], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, restored.Status);
        Assert.Equal(
            events.PrivateToken,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(restored.Body["sets"], exactMatch: false)[events.Withheld],
                    exactMatch: false)
                .GetValue<string>());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PollAsync(
        SetHost host,
        int count,
        string[] ack,
        CancellationToken cancellationToken
    )
    {
        using var response = await host.PostJsonAsync(
            PollPath,
            JsonSerializer.Serialize(
                new
                {
                    maxEvents = count,
                    returnImmediately = true,
                    ack,
                }),
            cancellationToken);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        return (response.StatusCode, Assert
            .IsType<JsonNode>(JsonNode.Parse(text), exactMatch: false)
            .AsObject());
    }

    private static async Task ArrangePollAsync(
        SetHost host,
        int count,
        string[] ack,
        CancellationToken cancellationToken
    )
    {
        var (status, _) = await PollAsync(host, count, ack, cancellationToken);
        Arranged(status == HttpStatusCode.OK, "the arranged poll succeeded");
    }

    private static async Task<MixedEligibility> ArrangeMixedEligibilityAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var withheld = await host.PublishAsync("account", "action", "/Users/private", cancellationToken);
        var privateToken = await host.Feeds.RecoverAsync(host.Actor, "account", false, withheld, cancellationToken);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        host.Authority.DisclosureRevision = "new-grant";
        var damaged = await host.PublishAsync("account", "action", "/Users/unreadable", cancellationToken);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var allowed = await host.PublishAsync("account", "action", "/Users/shared", cancellationToken);
        var allowedToken = await host.Feeds.RecoverAsync(host.Actor, "account", false, allowed, cancellationToken);
        await host.Db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Set_ScimSecurityEventDeliveries SET Content = X'00' WHERE Id = {damaged}",
            cancellationToken);

        var events = new MixedEligibility
        {
            Withheld = withheld,
            Damaged = damaged,
            Allowed = allowed,
            PrivateToken = privateToken,
            AllowedToken = allowedToken,
        };

        if (steps < 1)
        {
            return events;
        }

        await ArrangePollAsync(host, 0, [], cancellationToken);
        if (steps < 2)
        {
            return events;
        }

        await ArrangePollAsync(host, 1, [withheld, damaged, allowed], cancellationToken);
        if (steps < 3)
        {
            return events;
        }

        await ArrangePollAsync(host, 1, [], cancellationToken);
        if (steps < 4)
        {
            return events;
        }

        await ArrangePollAsync(host, 1, [withheld, damaged, allowed], cancellationToken);

        return events;
    }

    private sealed class MixedEligibility
    {
        internal required string Withheld { get; init; }
        internal required string Damaged { get; init; }
        internal required string Allowed { get; init; }
        internal required string? PrivateToken { get; init; }
        internal required string? AllowedToken { get; init; }
    }
}
