namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    // WHY: The attempt time runs out while the receiver holds the request, so the push cannot know whether the
    // receiver took the event.
    [Fact]
    public async Task SendNext_AttemptTimeExpiresAtTheReceiver_ThrowsTimeoutAndRecordsAnUnknownOutcome()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var clock = host.Clock;
        host.Authority.PushHandler = async http =>
        {
            clock.ExpireTimers();
            await Task.Delay(Timeout.InfiniteTimeSpan, http.RequestAborted);
        };

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.IsType<TimeoutException>(failure);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);
        Assert.Equal(
            ScimPushResult.Unknown,
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .Outcome);

        Assert.Null(state.ActiveLease);
    }

    // WHY: The push worker runs without the trace of the operation that published the item, so the attempt
    // continues the trace stored with the item.
    [Fact]
    public async Task SendNext_ItemPublishedInAnotherTrace_PushesItInThatTrace()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var telemetry = new ScimTelemetryCapture();
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        telemetry.Leave();

        // Act
        await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.Single(telemetry.Activities, activity => activity.OperationName == "scim.set.push");
    }

    [Fact]
    public async Task SendNext_CallerCancelsDuringTheAttempt_ThrowsOperationCanceled()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cancel = caller.CancelAsync;
        host.Authority.PushHandler = async http =>
        {
            await cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, http.RequestAborted);
        };

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", caller.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
    }
}
