namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>What the host does on its own: it reports a blocked publication and removes expired event data.</summary>
public sealed partial class ScimSetDeliveryTests
{
    private const int PublicationBlocked = 1109;

    [Fact]
    public async Task Patch_ChangeWithoutAFullFormForAFullOnlyFeed_LogsEvent1109WithoutTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeWithheldDisclosure(host);
        var created = await CreateWithPrivateNickNameAsync(host, cancellationToken);

        // Act
        await PatchPrivateTitleAsync(host, ResourceId(created.Resource), cancellationToken);

        // Assert
        var logged = Assert.Single(host.Log.Entries, entry => entry.EventId == PublicationBlocked);

        Assert.Equal(LogLevel.Warning, logged.Level);
        Assert.Contains("full-only", logged.Message, StringComparison.Ordinal);
        Assert.Contains("unrepresentable", logged.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private title", logged.Message, StringComparison.Ordinal);
    }

    // WHY: The entry says that the write is committed. A write that the strict agreement refused is not.
    [Fact]
    public async Task Patch_RefusedByAStrictFeed_LogsNoBlockedPublication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeWithheldDisclosure(host);
        var created = await CreateWithPrivateNickNameAsync(host, cancellationToken);
        host.Authority.Strict = true;

        // Act
        var failure = await Record.ExceptionAsync(() => PatchPrivateTitleAsync(
            host,
            ResourceId(created.Resource),
            cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
        Assert.DoesNotContain(host.Log.Entries, entry => entry.EventId == PublicationBlocked);
    }

    [Fact]
    public async Task RetentionWorker_AcknowledgedOriginalAtTheConfiguredWindow_RemovesIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(RetentionOptions(), cancellationToken);
        var (id, _, _) = await ArrangeLocalProcessingAsync(host, 0, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(2));

        // Act
        await RunRetentionUntilRemovedAsync(host, id, cancellationToken);

        // Assert
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);
        Assert.NotNull(evidence);
        Assert.False(evidence.OriginalPresent);
        Assert.NotNull(evidence.Acknowledged);
    }

    [Fact]
    public async Task RetentionWorker_OriginalWithinTheConfiguredWindow_KeepsItWhileItRemovesAnOlderOne()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(RetentionOptions(), cancellationToken);
        var (older, _, _) = await ArrangeLocalProcessingAsync(host, 0, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(1));
        var younger = await host.PublishAsync("account", "later", "/Users/2", cancellationToken);
        await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(1));

        // Act
        await RunRetentionUntilRemovedAsync(host, older, cancellationToken);

        // Assert
        Assert.NotNull(await host.Feeds.RecoverAsync(host.Actor, "account", false, younger, cancellationToken));
    }

    /// <summary>Wakes the workers of the host until the original of the event is gone.</summary>
    private static async Task RunRetentionUntilRemovedAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        ScimSetEvidence? evidence;
        do
        {
            host.Clock.ExpireTimers();
            await Task.Yield();
            evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken);
        } while (evidence is { OriginalPresent: true });
    }

    private static ScimSetTransportOptions RetentionOptions() => new()
    {
        PollTimeout = TimeSpan.FromMilliseconds(100),
        RecoveryWindow = TimeSpan.FromDays(2),
    };
}
