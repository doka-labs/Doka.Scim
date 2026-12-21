namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task SendNext_GatewayTimeoutFromTheReceiver_ThrowsAndRecordsAnUnknownOutcome()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, feed) = await ArrangeGatewayUncertaintyAsync(host, 0, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => host.Transport.SendNextAsync(
            host.Actor,
            "account",
            cancellationToken));

        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);

        // Assert
        Assert.IsType<HttpRequestException>(error);
        Assert.Equal(
            ScimPushResult.Unknown,
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .Outcome);
    }

    [Theory]
    [InlineData("without-replay-permission", 1)]
    [InlineData("without-attempt-budget", 2)]
    [InlineData("without-proof", 3)]
    public async Task Resume_UnknownOutcomeWithoutReplayPermissionAttemptBudgetOrProof_ReturnsFalse(
        string missing,
        int steps
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, feed) = await ArrangeGatewayUncertaintyAsync(host, steps, cancellationToken);

        // Act
        var resumed = await ResumeWithoutAsync(host, feed, id, missing, cancellationToken);

        // Assert
        Assert.False(resumed);
    }

    [Fact]
    public async Task Resume_UnknownOutcomeUnderAReplayPolicyWithTrustedProof_ReturnsTrue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, feed) = await ArrangeGatewayUncertaintyAsync(host, 4, cancellationToken);
        var revised = RevisedPolicy(feed);
        host.Authority.PushPolicy = _ => revised;

        // Act
        var resumed = await host.Pushes.ResumeAsync(
            feed,
            id,
            revised,
            TrustedReplay(feed, id, revised),
            cancellationToken);

        // Assert
        Assert.True(resumed);
    }

    [Fact]
    public async Task SendNext_ResumedEventBeforeItsRetryTime_ReturnsFalse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await ArrangeGatewayUncertaintyAsync(host, 5, cancellationToken);
        host.Authority.PushHandler = null;

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.False(sent);
    }

    [Fact]
    public async Task SendNext_ResumedEventAfterItsRetryTime_ConfirmsItOnTheSecondAttempt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, feed) = await ArrangeGatewayUncertaintyAsync(host, 6, cancellationToken);
        host.Clock.Advance(TimeSpan.FromSeconds(3));

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);
        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);

        // Assert
        Assert.True(sent);
        Assert.Equal(
            2,
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .Attempts);

        Assert.Equal(ScimPushResult.Confirmed, state.Outcome);
    }

    private static ScimPushPolicy RevisedPolicy(
        ScimSetFeed feed
    ) => new("default", feed.ReceiverId, "deduplicated-2") { ReplayUnknownOutcome = true };

    private static Func<ScimSetFeed, string, string, CancellationToken, Task<Guid?>> TrustedReplay(
        ScimSetFeed feed,
        string id,
        ScimPushPolicy revised
    ) => (bound, item, revision, _) => Task.FromResult<Guid?>(
        bound == feed && item == id && revision == revised.Revision
            ? Guid.NewGuid()
            : null);

    private static Task<bool> ResumeWithoutAsync(
        SetHost host,
        ScimSetFeed feed,
        string id,
        string missing,
        CancellationToken cancellationToken
    )
    {
        var revised = RevisedPolicy(feed);
        var verify = TrustedReplay(feed, id, revised);

        return missing switch
        {
            "without-replay-permission" => host.Pushes.ResumeAsync(
                feed,
                id,
                new ScimPushPolicy("default", feed.ReceiverId, "default-v1"),
                verify,
                cancellationToken),
            "without-attempt-budget" => host.Pushes.ResumeAsync(
                feed,
                id,
                revised with { MaximumAttempts = 1 },
                verify,
                cancellationToken),
            "without-proof" => host.Pushes.ResumeAsync(
                feed,
                id,
                revised,
                (_, _, _, _) => Task.FromResult<Guid?>(null),
                cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(missing)),
        };
    }

    private static async Task<(string Id, ScimSetFeed Feed)> ArrangeGatewayUncertaintyAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        host.Authority.PushHandler = http =>
        {
            http.Response.StatusCode = 504;
            return Task.CompletedTask;
        };

        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        if (steps < 1)
        {
            return (id, feed);
        }

        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        foreach (var (missing, step) in new[]
            {
                ("without-replay-permission", 2), ("without-attempt-budget", 3), ("without-proof", 4),
            })
        {
            if (steps < step)
            {
                return (id, feed);
            }

            Arranged(
                !await ResumeWithoutAsync(host, feed, id, missing, cancellationToken),
                "the event was not resumed " + missing);
        }

        if (steps < 5)
        {
            return (id, feed);
        }

        var revised = RevisedPolicy(feed);
        host.Authority.PushPolicy = _ => revised;
        Arranged(
            await host.Pushes.ResumeAsync(feed, id, revised, TrustedReplay(feed, id, revised), cancellationToken),
            "the event was resumed");

        if (steps < 6)
        {
            return (id, feed);
        }

        host.Authority.PushHandler = null;
        Arranged(
            !await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken),
            "the resumed event is not due");

        return (id, feed);
    }
}
