using System.Net.Sockets;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    // WHY: A connection that was never established carried no byte of the event, so the receiver cannot have it. An
    // unknown outcome would hold the event for a decision instead of retrying it.
    [Fact]
    public async Task SendNext_ReceiverRefusesTheConnection_RecordsATransientOutcomeWithARetryTime()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        using var closed = new ClosedPort();
        host.Authority.Endpoint = closed.Endpoint;

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.Equal(
            HttpRequestError.ConnectionError,
            Assert.IsType<HttpRequestException>(failure)
                .HttpRequestError);

        await AssertRetriedLaterAsync(host, id, cancellationToken);
    }

    // WHY: The top-level domain invalid never resolves, so the case depends on no name server.
    // https://www.rfc-editor.org/rfc/rfc6761#section-6.4
    [Fact]
    public async Task SendNext_ReceiverNameDoesNotResolve_RecordsATransientOutcomeWithARetryTime()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.Endpoint = new Uri("https://receiver.invalid");

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.Equal(
            HttpRequestError.NameResolutionError,
            Assert.IsType<HttpRequestException>(failure)
                .HttpRequestError);

        await AssertRetriedLaterAsync(host, id, cancellationToken);
    }

    [Fact]
    public async Task SendNext_ReceiverEndsTheConnectionAfterTheRequest_RecordsAnUnknownOutcome()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.PushHandler = http =>
        {
            http.Abort();

            return Task.CompletedTask;
        };

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.IsType<HttpRequestException>(failure);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var state = Assert.IsType<ScimPushState>(await host.Pushes.InspectAsync(feed, id, cancellationToken));
        Assert.Equal(ScimPushResult.Unknown, state.Outcome);
        Assert.Equal(ScimPushFailure.NoAnswer, state.Failure);
        Assert.True(state.Blocked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PushWorker_ReceiverUnreachableAndThenBack_DeliversTheEventOnARetry(
        bool resolves
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Authority.PushHandler = http =>
        {
            http.Response.StatusCode = 202;
            received.TrySetResult();

            return Task.CompletedTask;
        };

        await host.PublishAsync("ready", "txn", "/Users/1", cancellationToken);
        var reachable = host.Authority.Endpoint;
        using var closed = new ClosedPort();
        host.Authority.Endpoint = resolves
            ? closed.Endpoint
            : new Uri("https://receiver.invalid");

        // Act
        host.Authority.Work = [new ScimPublicationRecoveryFeed(host.Actor, "ready")];
        await host.Log.WaitForAsync(IsPushWorkerEntry, cancellationToken);
        host.Authority.Endpoint = reachable;
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await received.Task.WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1104,
            host.Log.Entries.First(IsPushWorkerEntry)
                .EventId);

        Assert.True(received.Task.IsCompletedSuccessfully);
    }

    private static async Task AssertRetriedLaterAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var state = Assert.IsType<ScimPushState>(await host.Pushes.InspectAsync(feed, id, cancellationToken));
        Assert.Equal(ScimPushResult.Transient, state.Outcome);
        Assert.Equal(ScimPushFailure.NotSent, state.Failure);
        Assert.Null(state.ActiveLease);
        Assert.False(state.Blocked);
        Assert.NotNull(state.Next);
    }

    /// <summary>Holds a loopback port without listening on it, so that a connection to it is refused.</summary>
    private sealed class ClosedPort : IDisposable
    {
        private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        internal ClosedPort()
        {
            _socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            Endpoint = new Uri("https://" + _socket.LocalEndPoint);
        }

        internal Uri Endpoint { get; }

        public void Dispose() => _socket.Dispose();
    }
}
