using System.IO;
using Doka.AspNetCore.Scim.Events;

namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>The time budget of one push attempt and what the store keeps when it ends.</summary>
public sealed partial class ScimSetDeliveryTests
{
    /// <summary>The attempt timeout in seconds: null for the default, and a shorter and a longer one.</summary>
    public static TheoryData<int?> AttemptTimeouts => [(int?)null, 10, 60];

    [Theory]
    [MemberData(nameof(AttemptTimeouts))]
    public async Task SendNext_AnswerJustBeforeTheAttemptTimeout_ConfirmsTheEvent(
        int? seconds
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var clock = host.Clock;
        host.Authority.PushPolicy = _ => TimeoutPolicy(seconds);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.PushHandler = http =>
        {
            clock.Elapse(TimeSpan.FromSeconds(seconds ?? 30) - TimeSpan.FromMilliseconds(1));
            http.Response.StatusCode = 202;

            return Task.CompletedTask;
        };

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.True(sent);
    }

    [Theory]
    [MemberData(nameof(AttemptTimeouts))]
    public async Task SendNext_NoAnswerAtTheAttemptTimeout_StoresTheTimeout(
        int? seconds
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var clock = host.Clock;
        host.Authority.PushPolicy = _ => TimeoutPolicy(seconds);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.PushHandler = async http =>
        {
            clock.Elapse(TimeSpan.FromSeconds(seconds ?? 30));
            await Task.Delay(Timeout.InfiniteTimeSpan, http.RequestAborted);
        };

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.IsType<TimeoutException>(failure);
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal(
            (ScimPushResult.Unknown, ScimPushFailure.Timeout),
            (Assert.NotNull(state.Outcome), Assert.NotNull(state.Failure)));

        Assert.Equal(TimeSpan.FromSeconds(seconds ?? 30), state.Deadline - state.Started);
        Assert.Null(state.ActiveLease);
    }

    // WHY: The receiver answers early and then stalls. The budget covers the whole exchange, so the time before the
    // headers and the time of the body add up.
    [Fact]
    public async Task SendNext_BodyStallsAfterEarlyHeaders_EndsAtTheTimeOfTheWholeAttempt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        using var receiver = new StalledReceiver(host.Clock, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10));
        var sender = new ScimSetTransport(receiver, host.Feeds, host.Pushes, new ScimSetTransportOptions(), host.Clock);

        // Act
        var failure = await Record.ExceptionAsync(() => sender.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.IsType<TimeoutException>(failure);
        Assert.True(receiver.BodyRead);
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal(
            (ScimPushResult.Unknown, ScimPushFailure.Timeout),
            (Assert.NotNull(state.Outcome), Assert.NotNull(state.Failure)));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData((long)uint.MaxValue)]
    public async Task SendNext_AttemptTimeoutOutsideTheTimerRange_StartsNoAttempt(
        long milliseconds
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.PushPolicy = _ => TimeoutPolicy(null) with
        {
            AttemptTimeout = TimeSpan.FromMilliseconds(milliseconds),
        };

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.True(failure is ArgumentOutOfRangeException or InvalidOperationException, $"Got: {failure}");
        Assert.Equal(0, (await PushStateAsync(host, id, cancellationToken)).Attempts);
    }

    // WHY: A shorter time that the host configures during an attempt applies to the next one. The running attempt
    // keeps the deadline that the store and every other worker of the installation know.
    [Fact]
    public async Task SendNext_TimeoutShortenedDuringTheAttempt_KeepsTheStoredDeadline()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (clock, authority) = (host.Clock, host.Authority);
        authority.PushPolicy = _ => TimeoutPolicy(30);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        authority.PushHandler = http =>
        {
            authority.PushPolicy = _ => TimeoutPolicy(5) with { Revision = "shorter" };
            clock.Elapse(TimeSpan.FromSeconds(20));
            http.Response.StatusCode = 202;

            return Task.CompletedTask;
        };

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.True(sent);
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal(TimeSpan.FromSeconds(30), state.Deadline - state.Started);
        Assert.Equal("timeout", state.PolicyRevision);
    }

    [Fact]
    public async Task SendNext_HostStopsDuringTheAttempt_StoresAnUnknownOutcomeAndReleasesTheLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stop = stopping.CancelAsync;
        host.Authority.PushHandler = async http =>
        {
            await stop();
            await Task.Delay(Timeout.InfiniteTimeSpan, http.RequestAborted);
        };

        // Act
        await ArrangeFailureAsync<OperationCanceledException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", stopping.Token));

        // Assert
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal(
            (ScimPushResult.Unknown, ScimPushFailure.Canceled),
            (Assert.NotNull(state.Outcome), Assert.NotNull(state.Failure)));

        Assert.Null(state.ActiveLease);
        Assert.Null(state.Acknowledged);
    }

    private static ScimPushPolicy TimeoutPolicy(
        int? seconds
    )
    {
        var policy = new ScimPushPolicy("default", "receiver", "timeout");

        return seconds is { } configured
            ? policy with { AttemptTimeout = TimeSpan.FromSeconds(configured) }
            : policy;
    }

    private static async Task<ScimPushState> PushStateAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        // WHY: The state is read under the feed of the publication, which stays the same when a case withdraws the
        // transmission.
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Publish, cancellationToken)).Feed;

        return Assert.IsType<ScimPushState>(await host.Pushes.InspectAsync(feed, id, cancellationToken));
    }

    /// <summary>Answers 202 after some time and lets more time pass while the client reads the body.</summary>
    private sealed class StalledReceiver : HttpMessageHandler, IHttpClientFactory
    {
        private readonly TimeSpan _body;
        private readonly Clock _clock;
        private readonly TimeSpan _headers;

        internal StalledReceiver(
            Clock clock,
            TimeSpan headers,
            TimeSpan body
        )
        {
            _clock = clock;
            _headers = headers;
            _body = body;
        }

        internal bool BodyRead { get; private set; }

        public HttpClient CreateClient(
            string name
        ) => new(this, false);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            _clock.Elapse(_headers);
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new Stalled(this) });
        }

        private sealed class Stalled : HttpContent
        {
            private readonly StalledReceiver _receiver;

            internal Stalled(
                StalledReceiver receiver
            )
            {
                _receiver = receiver;
            }

            protected override Task SerializeToStreamAsync(
                Stream stream,
                TransportContext? context
            ) => SerializeToStreamAsync(stream, context, CancellationToken.None);

            protected override Task SerializeToStreamAsync(
                Stream stream,
                TransportContext? context,
                CancellationToken cancellationToken
            )
            {
                _receiver.BodyRead = true;
                _receiver._clock.Elapse(_receiver._body);

                return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            protected override bool TryComputeLength(
                out long length
            )
            {
                length = 0;

                return false;
            }
        }
    }
}
