using Doka.AspNetCore.Scim.Events;

namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>What each answer of a receiver does to the event and to its next attempt.</summary>
public sealed partial class ScimSetDeliveryTests
{
    // WHY: The body of the acknowledgment must be empty, so a 202 with content is no acknowledgment.
    // https://www.rfc-editor.org/rfc/rfc8935#section-2.2
    [Fact]
    public async Task SendNext_202WithABody_StoresNoAcknowledgment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.PushHandler = async http =>
        {
            http.Response.StatusCode = 202;
            await http.Response.WriteAsync("accepted", http.RequestAborted);
        };

        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.NotNull(failure);
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal(ScimPushResult.Unknown, state.Outcome);
        Assert.Null(state.Acknowledged);
        Assert.Null(state.Failure);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task SendNext_ReceiverRefusesTheSender_BlocksTheEventUntilItIsResumed(
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var requests = AnswerPushes(host, status, null);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        host.Clock.Advance(TimeSpan.FromDays(1));

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.False(sent);
        Assert.Equal(1, requests.Count);
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal((ScimPushResult.Blocked, true), (Assert.NotNull(state.Outcome), state.Blocked));
        Assert.Null(state.Failure);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task SendNext_BlockedEventResumedAfterTheReceiverWasRepaired_DeliversIt(
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, status, null);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        AnswerPushes(host, 202, null);
        Arranged(
            await host.Pushes.ResumeAsync(
                feed,
                id,
                new ScimPushPolicy("default", feed.ReceiverId, "repaired"),
                Repaired,
                cancellationToken),
            "the blocked event resumes");

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.True(sent);
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal((ScimPushResult.Confirmed, 2), (Assert.NotNull(state.Outcome), state.Attempts));
    }

    [Theory]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task SendNext_ReceiverIsTemporarilyUnavailable_RetriesTheEvent(
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, status, null);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        var failed = await PushStateAsync(host, id, cancellationToken);
        AnswerPushes(host, 202, null);
        host.Clock.Advance(TimeSpan.FromSeconds(2));

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.Equal((ScimPushResult.Transient, false), (Assert.NotNull(failed.Outcome), failed.Blocked));
        Assert.Null(failed.Failure);
        Assert.True(sent);
    }

    // WHY: The receiver examined the event and refused it. The same event would be refused again.
    // https://www.rfc-editor.org/rfc/rfc8935#section-2.3
    [Fact]
    public async Task SendNext_EventTheReceiverRejectedWith400_IsNotSentAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var requests = AnswerPushes(host, 400, null);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        host.Clock.Advance(TimeSpan.FromDays(1));

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.False(sent);
        Assert.Equal(1, requests.Count);
        Assert.True((await PushStateAsync(host, id, cancellationToken)).Blocked);
    }

    // WHY: The attempt count and the window belong to the event, not to the process or to the policy revision. A
    // backoff that started over would press on a receiver that is still down.
    [Fact]
    public async Task SendNext_SecondFailureAfterARestartAndANewPolicyRevision_UsesTheSecondWindow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, 503, null);
        host.Authority.PushPolicy = _ => new ScimPushPolicy("default", "receiver", "one");
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        host.Authority.PushPolicy = _ => new ScimPushPolicy("default", "receiver", "two");
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        await using var restarted = host.SecondPublisher();
        await using var scope = restarted.CreateAsyncScope();
        var transport = scope.ServiceProvider.GetRequiredService<ScimSetTransport>();

        // Act
        await ArrangeFailureAsync<HttpRequestException>(() => transport.SendNextAsync(
            host.Actor,
            "account",
            cancellationToken));

        // Assert
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal((2, "two"), (state.Attempts, state.PolicyRevision));
        Assert.Equal(TimeSpan.FromSeconds(4), state.Window);
        Assert.InRange(Assert.NotNull(state.Jitter), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));
    }

    [Theory]
    [InlineData("before")]
    [InlineData("after")]
    public async Task SendNext_RetryAfterBeyondTheRetryBudget_StartsNoFurtherAttempt(
        string due
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var requests = AnswerPushes(host, 503, "120");
        host.Authority.PushPolicy = _ => new ScimPushPolicy("default", "receiver", "finite")
        {
            RetryBudget = TimeSpan.FromMinutes(1),
        };

        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        host.Clock.Advance(
            due == "before"
                ? TimeSpan.FromSeconds(61)
                : TimeSpan.FromMinutes(5));

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.False(sent);
        Assert.Equal(1, requests.Count);
    }

    [Theory]
    [InlineData("attempts")]
    [InlineData("time")]
    public async Task SendNext_ExhaustedRetryLimit_BlocksTheEventVisibly(
        string limit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var requests = AnswerPushes(host, 503, null);
        host.Authority.PushPolicy = _ => FinitePolicy(limit);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeExhaustionAsync(host, cancellationToken);

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.False(sent);
        Assert.Equal(2, requests.Count);
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal((2, true), (state.Attempts, state.Blocked));
        Assert.Null(state.Acknowledged);
    }

    [Fact]
    public async Task Resume_ExhaustedEventUnderTheSameLimit_ReturnsFalse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, 503, null);
        host.Authority.PushPolicy = _ => FinitePolicy("attempts");
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeExhaustionAsync(host, cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;

        // Act
        var resumed = await host.Pushes.ResumeAsync(feed, id, FinitePolicy("attempts"), Repaired, cancellationToken);

        // Assert
        Assert.False(resumed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resume_ExhaustedEventUnderAHigherLimit_NeedsTheRepairProof(
        bool proven
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, 503, null);
        host.Authority.PushPolicy = _ => FinitePolicy("attempts");
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await ArrangeExhaustionAsync(host, cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;

        // Act
        var resumed = await host.Pushes.ResumeAsync(
            feed,
            id,
            FinitePolicy("attempts") with { MaximumAttempts = 3 },
            proven
                ? Repaired
                : (_, _, _, _) => Task.FromResult<Guid?>(null),
            cancellationToken);

        // Assert
        Assert.Equal(proven, resumed);
    }

    [Fact]
    public void Window_DefaultPolicy_DoublesFromTwoSecondsToFiveMinutes()
    {
        // Arrange
        var policy = new ScimPushPolicy("default", "receiver", "one");

        // Act
        var windows = Enumerable
            .Range(1, 9)
            .Select(policy.Window)
            .Select(window => (int)window.TotalSeconds)
            .ToArray();

        // Assert
        Assert.Equal([2, 4, 8, 16, 32, 64, 128, 256, 300], windows);
    }

    [Theory]
    [InlineData("receiver-limit")]
    [InlineData("installation-limit")]
    [InlineData("initial-window")]
    [InlineData("maximum-window")]
    [InlineData("growth-factor")]
    [InlineData("jitter-minimum")]
    [InlineData("jitter-maximum")]
    [InlineData("jitter-order")]
    [InlineData("maximum-attempts")]
    [InlineData("retry-budget")]
    [InlineData("previous-installation")]
    [InlineData("previous-receiver")]
    public void Validate_ValueOutsideItsRange_Throws(
        string value
    )
    {
        // Arrange
        var policy = new ScimPushPolicy("default", "receiver", "one");
        var invalid = value switch
        {
            "receiver-limit" => policy with { ReceiverLimit = 0 },
            "installation-limit" => policy with { InstallationLimit = 0 },
            "initial-window" => policy with { InitialWindow = TimeSpan.Zero },
            "maximum-window" => policy with { MaximumWindow = TimeSpan.FromSeconds(1) },
            "growth-factor" => policy with { GrowthFactor = 0.5m },
            "jitter-minimum" => policy with { JitterMinimum = 0m },
            "jitter-maximum" => policy with { JitterMaximum = 1.1m },
            "jitter-order" => policy with
            {
                JitterMinimum = 0.8m,
                JitterMaximum = 0.7m,
            },
            "maximum-attempts" => policy with { MaximumAttempts = 0 },
            "retry-budget" => policy with { RetryBudget = TimeSpan.Zero },
            "previous-installation" => policy with { PreviousInstallations = [" "] },
            "previous-receiver" => policy with { PreviousReceiverGroups = [" "] },
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        };

        // Act
        var error = Record.Exception(invalid.Validate);

        // Assert
        Assert.True(error is ArgumentOutOfRangeException or InvalidOperationException, $"Got: {error}");
    }

    private static Task<Guid?> Repaired(
        ScimSetFeed feed,
        string eventId,
        string revision,
        CancellationToken cancellationToken
    ) => Task.FromResult<Guid?>(Guid.NewGuid());

    private static ScimPushPolicy FinitePolicy(
        string limit
    )
    {
        var policy = new ScimPushPolicy("default", "receiver", "finite");

        return limit == "attempts"
            ? policy with { MaximumAttempts = 2 }
            : policy with { RetryBudget = TimeSpan.FromSeconds(5) };
    }

    /// <summary>Fails an event twice; the second failure uses up both finite limits.</summary>
    private static async Task ArrangeExhaustionAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await ArrangeFailureAsync<HttpRequestException>(()
                => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

            host.Clock.Advance(TimeSpan.FromSeconds(4));
        }

        host.Clock.Advance(TimeSpan.FromHours(1));
    }

    /// <summary>Lets the receiver answer every push with a status and counts the requests it got.</summary>
    private static RequestCount AnswerPushes(
        SetHost host,
        int status,
        string? retryAfter
    )
    {
        var count = new RequestCount();
        host.Authority.PushHandler = http =>
        {
            count.Add();
            http.Response.StatusCode = status;
            if (retryAfter is not null)
            {
                http.Response.Headers.RetryAfter = retryAfter;
            }

            return Task.CompletedTask;
        };

        return count;
    }

    /// <summary>Counts the requests that reached a receiver.</summary>
    private sealed class RequestCount
    {
        private int _count;

        internal int Count => Volatile.Read(ref _count);

        internal void Add() => Interlocked.Increment(ref _count);
    }
}
