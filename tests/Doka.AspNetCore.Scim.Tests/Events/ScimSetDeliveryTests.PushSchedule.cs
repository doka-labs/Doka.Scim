namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly ScimPushPolicy s_schedulePolicy = new("install", "physical", "r2")
    {
        InitialWindow = TimeSpan.FromSeconds(4),
        GrowthFactor = 1.5m,
        JitterMinimum = 0.25m,
        JitterMaximum = 0.5m,
        HonorRetryAfter = false,
    };

    private static readonly ScimPushPolicy s_originalOwner = new("installation-a", "group-a", "one")
    {
        ReplayUnknownOutcome = true,
    };

    private static readonly ScimPushPolicy s_regroupedOwner = new("installation-b", "group-b", "two")
    {
        PreviousInstallations = ["installation-a"],
        PreviousReceiverGroups = ["group-a"],
    };

    [Fact]
    public void Window_ConfiguredGrowth_GrowsFromTheInitialWindowAndStopsAtTheMaximum()
    {
        // Act
        var third = s_schedulePolicy.Window(3);
        var last = s_schedulePolicy.Window(int.MaxValue);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(9), third);
        Assert.Equal(s_schedulePolicy.MaximumWindow, last);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_JitterRangeOrGrowthFactorWithoutSpread_ThrowsInvalidOperation(
        bool jitter
    )
    {
        // Arrange
        var policy = jitter
            ? s_schedulePolicy with { JitterMinimum = s_schedulePolicy.JitterMaximum }
            : s_schedulePolicy with { GrowthFactor = 1m };

        // Act
        var error = Record.Exception(policy.Validate);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public async Task Finish_TransientResultStoredLaterThanItWasObserved_SchedulesFromTheObservedResponseTime()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var id = await host.PublishAsync("account", "test", "/Users/A", cancellationToken);
        var attempt = await host.Pushes.BeginAsync(feed, s_schedulePolicy, cancellationToken);
        var received = host.Clock.GetUtcNow();
        host.Clock.Advance(TimeSpan.FromHours(2));

        // Act
        await host.Pushes.FinishAsync(
            feed,
            s_schedulePolicy,
            Arranged(attempt) with { ObservedAt = received },
            ScimPushResult.Transient,
            received.AddHours(5),
            cancellationToken);

        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);
        var retry = await host.Pushes.BeginAsync(feed, s_schedulePolicy, cancellationToken);

        // Assert
        Assert.IsType<ScimPushAttempt>(attempt);
        Assert.Equal(
            received,
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .FailedAt);

        Assert.InRange(Assert.NotNull(state.Jitter), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Assert.Equal(received + state.Jitter, state.Next);
        Assert.Equal(received.AddHours(5), state.RetryAfter);
        Assert.Equal(
            id,
            Assert.IsType<ScimPushAttempt>(retry, exactMatch: false)
                .Item.Id);
    }

    [Fact]
    public async Task Recover_RegroupedOwnerThatDoesNotNameThePreviousInstallation_ReturnsFalse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var lease = await host.Pushes.BeginAsync(feed, s_originalOwner, cancellationToken);
        host.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        var recovered = await host.Pushes.RecoverAsync(
            feed,
            s_regroupedOwner with { PreviousInstallations = [] },
            id,
            Arranged(lease)
                .Lease,
            (_, _, _, _) => Task.FromResult(true),
            cancellationToken);

        // Assert
        Assert.IsType<ScimPushAttempt>(lease);
        Assert.False(recovered);
    }

    [Fact]
    public async Task Recover_RegroupedOwnerNamingThePreviousInstallationAndReceiverGroup_ReturnsTrue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, feed, lease) = await ArrangeRegroupedOwnerAsync(host, 1, cancellationToken);

        // Act
        var recovered = await host.Pushes.RecoverAsync(
            feed,
            s_regroupedOwner,
            id,
            lease,
            (_, _, _, _) => Task.FromResult(true),
            cancellationToken);

        // Assert
        Assert.True(recovered);
    }

    [Fact]
    public async Task Begin_RecoveredUnknownOutcomeAfterReplayPermissionWasWithdrawn_ReturnsNoAttemptAndBlocksTheEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, feed, _) = await ArrangeRegroupedOwnerAsync(host, 2, cancellationToken);
        host.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        var attempt = await host.Pushes.BeginAsync(feed, s_regroupedOwner, cancellationToken);
        var state = await host.Pushes.InspectAsync(feed, id, cancellationToken);

        // Assert
        Assert.Null(attempt);
        Assert.Equal(
            ScimPushResult.Unknown,
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .Outcome);

        Assert.True(state.Blocked);
        Assert.Equal(1, state.Attempts);
    }

    private static async Task<(string Id, ScimSetFeed Feed, string Lease)> ArrangeRegroupedOwnerAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var lease = Arranged(await host.Pushes.BeginAsync(feed, s_originalOwner, cancellationToken));
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        Arranged(
            !await host.Pushes.RecoverAsync(
                feed,
                s_regroupedOwner with { PreviousInstallations = [] },
                id,
                lease.Lease,
                (_, _, _, _) => Task.FromResult(true),
                cancellationToken),
            "recovery without the previous installation was refused");

        if (steps < 2)
        {
            return (id, feed, lease.Lease);
        }

        Arranged(
            await host.Pushes.RecoverAsync(
                feed,
                s_regroupedOwner,
                id,
                lease.Lease,
                (_, _, _, _) => Task.FromResult(true),
                cancellationToken),
            "the regrouped owner recovered the lease");

        return (id, feed, lease.Lease);
    }
}
