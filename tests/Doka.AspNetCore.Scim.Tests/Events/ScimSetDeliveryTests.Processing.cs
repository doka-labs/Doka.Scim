namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Pending_ReceivedEvent_ListsTheEvent(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, feed, _) = await ArrangeLocalProcessingAsync(host, 0, cancellationToken);

        // Act
        var pending = await host
            .Scoped<IScimSetProcessingStore>()
            .PendingAsync(feed, 5, cancellationToken);

        // Assert
        Assert.Equal(id, Assert.Single(pending));
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Process_ReceivedEvent_ReturnsTrue(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, _, _) = await ArrangeLocalProcessingAsync(host, 0, cancellationToken);

        // Act
        var processed = await ApplyOnceAsync(host, id, cancellationToken);

        // Assert
        Assert.True(processed);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Process_EventAlreadyProcessed_ReturnsFalseAndKeepsTheSingleLocalCommit(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, feed, _) = await ArrangeLocalProcessingAsync(host, 1, cancellationToken);

        // Act
        var repeated = await ApplyAgainAsync(host, id, cancellationToken);
        var applied = await host.Db.Applied.CountAsync(cancellationToken);
        var pending = await host
            .Scoped<IScimSetProcessingStore>()
            .PendingAsync(feed, 5, cancellationToken);

        // Assert
        Assert.False(repeated);
        Assert.Equal(1, applied);
        Assert.Empty(pending);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Clean_ProcessedOriginalWithoutAReleaseProof_KeepsTheOriginal(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, _, _) = await ArrangeLocalProcessingAsync(host, 2, cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);

        // Act
        await host
            .Scoped<IScimSetProcessingStore>()
            .CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(90), 5, cancellationToken);

        var kept = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.NotNull(original);
        Assert.Equal(original, kept);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ReleaseOriginal_UnrelatedResultRevision_ReturnsFalse(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, feed, _) = await ArrangeLocalProcessingAsync(host, 3, cancellationToken);

        // Act
        var released = await host
            .Scoped<IScimSetProcessingStore>()
            .ReleaseOriginalAsync(feed, id, "unrelated", "recovery-proof", cancellationToken);

        // Assert
        Assert.False(released);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ReleaseOriginal_MatchingResultRevision_RemovesTheOriginalAndKeepsTheEvidence(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, feed, _) = await ArrangeLocalProcessingAsync(host, 4, cancellationToken);
        var processor = host.Scoped<IScimSetProcessingStore>();

        // Act
        var released = await processor.ReleaseOriginalAsync(feed, id, "local-rev", "recovery-proof", cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);
        await processor.CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(90), 5, cancellationToken);
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.True(released);
        Assert.Null(original);
        Assert.NotNull(evidence);
        Assert.False(evidence.OriginalPresent);
        Assert.Equal("local-rev", evidence.ResultRevision);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Evidence_ProcessedEventPastTheReplayProtectionPeriod_ReturnsNull(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (id, _, _) = await ArrangeLocalProcessingAsync(host, 5, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(91));

        // Act
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Null(evidence);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PostPush_ReplayOfACleanedEvent_Returns202WithoutProcessingItAgain(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(tracking, cancellationToken);
        var (_, feed, original) = await ArrangeLocalProcessingAsync(host, 6, cancellationToken);
        var processor = host.Scoped<IScimSetProcessingStore>();

        // Act
        using var ack = await host.PostSetAsync(original, cancellationToken);
        var pending = await processor.PendingAsync(feed, 5, cancellationToken);
        var applied = await host.Db.Applied.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, ack.StatusCode);
        Assert.Empty(pending);
        Assert.Equal(1, applied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Read_DisclosureChangesDuringTheStoreRead_Throws403(
        bool evidence
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await host.OriginalAsync("account", id, cancellationToken);
        var read = ArrangeDisclosureChangeDuringRead(host, evidence, id, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(read);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Recover_DisclosureRestoredAfterARefusedRead_ReturnsTheOriginal(
        bool evidence
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);
        await ArrangeRefusalAsync(ArrangeDisclosureChangeDuringRead(host, evidence, id, cancellationToken), 403);
        host.Authority.ResolvingRecovery = null;
        host.Authority.DisclosureRevision = null;

        // Act
        var restored = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.IsType<string>(original);
        Assert.Equal(original, restored);
    }

    [Fact]
    public async Task Recover_DisclosureRevisionChangedAfterPublication_Throws403AndKeepsTheOriginal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);
        host.Authority.DisclosureRevision = "restricted";

        // Act
        var denied = await Record.ExceptionAsync(() => host.Feeds.RecoverAsync(
            host.Actor,
            "account",
            false,
            id,
            cancellationToken));

        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.NotNull(original);
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(denied)
                .Status);

        Assert.True(
            Assert.IsType<ScimSetEvidence>(evidence, exactMatch: false)
                .OriginalPresent);
    }

    [Fact]
    public async Task Recover_DisclosureRevisionRestoredAfterARefusal_ReturnsTheOriginal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        host.Authority.DisclosureRevision = "restricted";
        await ArrangeRefusalAsync(
            () => host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken),
            403);

        host.Authority.DisclosureRevision = null;

        // Act
        var restored = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.Equal(original, restored);
    }

    private static Func<Task> ArrangeDisclosureChangeDuringRead(
        SetHost host,
        bool evidence,
        string id,
        CancellationToken cancellationToken
    )
    {
        var reads = 0;
        host.Authority.ResolvingRecovery = () =>
        {
            if (++reads == 2)
            {
                host.Authority.DisclosureRevision = "restricted";
            }
        };

        return evidence
            ? () => host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken)
            : () => host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);
    }

    private static Task<bool> ApplyOnceAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    ) => host.Feeds.ProcessAsync(
        host.Actor,
        "account",
        id,
        (claims, _) =>
        {
            host.Db.Applied.Add(
                new AppliedEvent { Id = Assert.IsType<string>(Text(claims, "jti"), exactMatch: false) });

            return Task.FromResult(new ScimSetProcessingProof("local-rev"));
        },
        cancellationToken);

    private static Task<bool> ApplyAgainAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    ) => host.Feeds.ProcessAsync(
        host.Actor,
        "account",
        id,
        (_, _) => throw new InvalidOperationException("Duplicate processing."),
        cancellationToken);

    private static async Task<(string Id, ScimSetFeed Feed, string Original)> ArrangeLocalProcessingAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var processor = host.Scoped<IScimSetProcessingStore>();
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Process, cancellationToken)).Feed;
        var original = Arranged(await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken));
        if (steps < 1)
        {
            return (id, feed, original);
        }

        Arranged(await ApplyOnceAsync(host, id, cancellationToken), "the event was processed");
        if (steps < 2)
        {
            return (id, feed, original);
        }

        Arranged(!await ApplyAgainAsync(host, id, cancellationToken), "the repeat was not processed");
        if (steps < 3)
        {
            return (id, feed, original);
        }

        await processor.CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(90), 5, cancellationToken);
        if (steps < 4)
        {
            return (id, feed, original);
        }

        Arranged(
            !await processor.ReleaseOriginalAsync(feed, id, "unrelated", "recovery-proof", cancellationToken),
            "the unrelated proof was refused");

        if (steps < 5)
        {
            return (id, feed, original);
        }

        Arranged(
            await processor.ReleaseOriginalAsync(feed, id, "local-rev", "recovery-proof", cancellationToken),
            "the original was released");

        await processor.CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(90), 5, cancellationToken);
        if (steps < 6)
        {
            return (id, feed, original);
        }

        host.Clock.Advance(TimeSpan.FromDays(91));
        await processor.CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(90), 5, cancellationToken);

        return (id, feed, original);
    }
}
