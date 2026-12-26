using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task RecoveryWorker_FirstFeedFails_ReleasesTheBlockOfTheRemainingFeed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, block) = await ArrangeWithheldPatchAsync(host, 4, cancellationToken);
        var feed = (await host.GrantAsync("full-only", ScimSetFeedOperation.Poll, cancellationToken)).Feed;
        host.Authority.Correction = Arranged(block)
            .Transaction;

        host.Authority.CorrectionRequiresManualRelease = false;

        // Act
        host.Authority.RecoveryWork =
        [
            new ScimPublicationRecoveryFeed(host.Actor, "denied"),
            new ScimPublicationRecoveryFeed(host.Actor, "full-only"),
        ];

        while ((await host.Sets.BlocksAsync(feed, 5, null, cancellationToken)).Count != 0)
        {
            host.Clock.ExpireTimers();
            await Task.Yield();
        }

        // Assert
        var delivered = await ScimSetFeedDrain.DeliverAllAsync(host.Sets, feed, cancellationToken);
        Assert.Equal(2, delivered.Count);
        var claims = Claims(await host.OriginalAsync("full-only", delivered[1].Id, cancellationToken), host.Key);

        Assert.True(
            claims
                .GetProperty("events")
                .TryGetProperty(PatchNotice, out _));
    }

    [Fact]
    public async Task RecoveryWorker_FirstFeedFails_LogsEvent1108WithTheFailedFeed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        host.Authority.RecoveryWork =
        [
            new ScimPublicationRecoveryFeed(host.Actor, "denied"), new ScimPublicationRecoveryFeed(host.Actor, "ready"),
        ];

        host.Clock.ExpireTimers();
        await host.Log.WaitForAsync(IsRecoveryWorkerEntry, cancellationToken);

        // Assert
        var logged = host.Log.Entries.First(IsRecoveryWorkerEntry);
        Assert.Equal(1108, logged.EventId);
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Contains("denied", logged.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecoveryWorker_DirectoryFails_LogsEvent1103()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        host.Authority.RecoveryWorkFails = true;
        host.Clock.ExpireTimers();
        await host.Log.WaitForAsync(IsRecoveryWorkerEntry, cancellationToken);

        // Assert
        var logged = host.Log.Entries.First(IsRecoveryWorkerEntry);
        Assert.Equal(1103, logged.EventId);
        Assert.Equal(LogLevel.Error, logged.Level);
    }

    private static bool IsRecoveryWorkerEntry(
        ScimTestLog.Entry entry
    ) => entry.Category.EndsWith("ScimPublicationRecoveryWorker", StringComparison.Ordinal);
}
