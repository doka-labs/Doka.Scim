using System.Globalization;
using System.IO.Pipelines;
using Microsoft.Extensions.Primitives;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task PostPush_DisclosureChangesWhileTheBodyIsRead_Returns409WithoutAReceipt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/pending", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);

        // Act
        using var response = await PushWithDisclosureChangeDuringBodyAsync(host, original, cancellationToken);
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Null(evidence);
    }

    [Fact]
    public async Task PostPush_SameEventAfterAConflictingDelivery_Returns202AndStoresTheReceipt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/pending", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        using (var conflict = await PushWithDisclosureChangeDuringBodyAsync(host, original, cancellationToken))
        {
            Arranged(conflict.StatusCode == HttpStatusCode.Conflict, "the first delivery conflicted");
        }

        // Act
        using var accepted = await host.PostSetAsync(original, cancellationToken);
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.NotNull(evidence);
    }

    [Fact]
    public async Task SendNext_429WithAFutureRetryAfterDate_PersistsThatDateAndWaitsForItPlusTheBackoff()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var date = ArrangeThrottlingReceiver(host, "date");
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await using var other = host.SecondPublisher();

        // Act
        var throttled = await SendThrottledAsync(host, other, id, cancellationToken);

        // Assert
        var next = AssertThrottled(throttled);
        Assert.False(next.Blocked);
        Assert.False(next.InvalidRetryAfter);
        Assert.InRange(Assert.NotNull(next.Jitter), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Assert.Equal(date, next.RetryAfter);
        Assert.Equal(next.RetryAfter + next.Jitter, next.Next);
    }

    [Fact]
    public async Task SendNext_429WithAPastRetryAfterDate_PersistsThatDateAndRetriesAfterTheBackoff()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var date = ArrangeThrottlingReceiver(host, "past");
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await using var other = host.SecondPublisher();

        // Act
        var throttled = await SendThrottledAsync(host, other, id, cancellationToken);

        // Assert
        var next = AssertThrottled(throttled);
        Assert.False(next.Blocked);
        Assert.False(next.InvalidRetryAfter);
        Assert.InRange(Assert.NotNull(next.Jitter), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Assert.Equal(date, next.RetryAfter);
        Assert.Equal(next.FailedAt + next.Jitter, next.Next);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("601")]
    [InlineData("001")]
    public async Task SendNext_429WithRetryAfterSeconds_PersistsTheDeadlineFromTheResponseTimeAndTheBackoff(
        string header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeThrottlingReceiver(host, header);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await using var other = host.SecondPublisher();

        // Act
        var throttled = await SendThrottledAsync(host, other, id, cancellationToken);

        // Assert
        var next = AssertThrottled(throttled);
        Assert.False(next.Blocked);
        Assert.False(next.InvalidRetryAfter);
        Assert.InRange(Assert.NotNull(next.Jitter), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Assert.Equal(
            Assert
                .NotNull(next.FailedAt)
                .AddSeconds(int.Parse(header, CultureInfo.InvariantCulture)),
            next.RetryAfter);

        Assert.Equal(next.RetryAfter + next.Jitter, next.Next);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("yesterday")]
    public async Task SendNext_429WithAnUnusableRetryAfter_PersistsOnlyTheBackoffAndFlagsTheHeader(
        string header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeThrottlingReceiver(host, header);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await using var other = host.SecondPublisher();

        // Act
        var throttled = await SendThrottledAsync(host, other, id, cancellationToken);

        // Assert
        var next = AssertThrottled(throttled);
        Assert.False(next.Blocked);
        Assert.True(next.InvalidRetryAfter);
        Assert.InRange(Assert.NotNull(next.Jitter), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Assert.Null(next.RetryAfter);
        Assert.Equal(next.FailedAt + next.Jitter, next.Next);
    }

    [Fact]
    public async Task SendNext_429WithRetryAfterSecondsBeyondTheRepresentableTime_BlocksTheDelivery()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeThrottlingReceiver(host, "999999999999999999999999999");
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await using var other = host.SecondPublisher();

        // Act
        var throttled = await SendThrottledAsync(host, other, id, cancellationToken);

        // Assert
        var next = AssertThrottled(throttled);
        Assert.True(next.Blocked);
        Assert.False(next.InvalidRetryAfter);
        Assert.Null(next.Next);
        Assert.Equal(DateTimeOffset.MaxValue, next.RetryAfter);
    }

    [Fact]
    public async Task PushWorker_DirectoryListsADeniedFeedBeforeAnAuthorizedFeed_DeliversTheAuthorizedFeed()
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

        // Act
        host.Authority.Work =
        [
            new ScimPublicationRecoveryFeed(host.Actor, "denied"), new ScimPublicationRecoveryFeed(host.Actor, "ready"),
        ];

        await received.Task.WaitAsync(cancellationToken);

        // Assert
        Assert.True(received.Task.IsCompletedSuccessfully);
    }

    private static ScimPushState AssertThrottled(
        ThrottledSend throttled
    )
    {
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            Assert.IsType<HttpRequestException>(throttled.Failure)
                .StatusCode);

        var next = throttled.State;
        Assert.NotNull(next);
        Assert.Equal(ScimPushResult.Transient, next.Outcome);
        Assert.Null(next.ActiveLease);
        Assert.Null(throttled.EarlyAttempt);
        Assert.Equal(next, throttled.StateAfterTheEarlyAttempt);

        return next;
    }

    private static async Task<HttpResponseMessage> PushWithDisclosureChangeDuringBodyAsync(
        SetHost host,
        string original,
        CancellationToken cancellationToken
    )
    {
        var bytes = Encoding.ASCII.GetBytes(original);
        var pipe = new Pipe();
        using var content = new StreamContent(pipe.Reader.AsStream());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        var resolved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Authority.ReceiveGrantResolved = resolved;
        await pipe.Writer.WriteAsync(bytes.AsMemory(0, 1), cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/Events/account/Push", UriKind.Relative));
        request.Content = content;
        request.Headers.ExpectContinue = true;
        var delivery = host.Client.SendAsync(request, cancellationToken);
        try
        {
            await resolved.Task.WaitAsync(cancellationToken);
            host.Authority.DisclosureRevision = "updated";
            await pipe.Writer.WriteAsync(bytes.AsMemory(1), cancellationToken);
        }
        finally
        {
            await pipe.Writer.CompleteAsync();
        }

        return await delivery;
    }

    private static DateTimeOffset ArrangeThrottlingReceiver(
        SetHost host,
        string header
    )
    {
        var date = DateTimeOffset.FromUnixTimeSeconds(
            host
                .Clock
                .GetUtcNow()
                .AddMinutes(
                    header == "past"
                        ? -10
                        : 10)
                .ToUnixTimeSeconds());

        host.Authority.PushHandler = http =>
        {
            http.Response.StatusCode = 429;
            http.Response.Headers.RetryAfter = header switch
            {
                "date" or "past" => date.ToString("R", CultureInfo.InvariantCulture),
                "duplicate" => new StringValues(["3", "7"]),
                _ => header,
            };

            return Task.CompletedTask;
        };

        return date;
    }

    private static async Task<ThrottledSend> SendThrottledAsync(
        SetHost host,
        ServiceProvider other,
        string id,
        CancellationToken cancellationToken
    )
    {
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        await using var restarted = other.CreateAsyncScope();
        var store = restarted.ServiceProvider.GetRequiredService<IScimPushStore>();
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var state = await store.InspectAsync(feed, id, cancellationToken);
        var early = await store.BeginAsync(
            feed,
            new ScimPushPolicy("default", feed.ReceiverId, "default-v1"),
            cancellationToken);

        return new ThrottledSend
        {
            Failure = failure,
            State = state,
            EarlyAttempt = early,
            StateAfterTheEarlyAttempt = await store.InspectAsync(feed, id, cancellationToken),
        };
    }

    private sealed class ThrottledSend
    {
        internal required Exception? Failure { get; init; }
        internal required ScimPushState? State { get; init; }
        internal required ScimPushAttempt? EarlyAttempt { get; init; }
        internal required ScimPushState? StateAfterTheEarlyAttempt { get; init; }
    }
}
