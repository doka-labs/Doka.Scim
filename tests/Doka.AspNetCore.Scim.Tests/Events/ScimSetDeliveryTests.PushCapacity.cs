namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly ScimPushPolicy s_sharedCapacity = new("install", "endpoint", "r1")
    {
        InstallationLimit = 1,
        ReceiverLimit = 1,
        ReplayUnknownOutcome = true,
    };

    [Fact]
    public async Task Begin_SecondFeedWhileTheSharedCapacityIsLeased_ReturnsNoAttemptEvenAfterTheLeaseAged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var peer = host.Services.CreateAsyncScope();
        var secondWorker = peer.ServiceProvider.GetRequiredService<IScimPushStore>();
        var journey = await ArrangeCapacityAsync(host, secondWorker, 0, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(journey.Feed, s_sharedCapacity, cancellationToken);
        var busy = await secondWorker.BeginAsync(journey.Second, s_sharedCapacity, cancellationToken);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var stillBusy = await secondWorker.BeginAsync(journey.Second, s_sharedCapacity, cancellationToken);

        // Assert
        Assert.NotNull(attempt);
        Assert.Null(busy);
        Assert.Null(stillBusy);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Recover_LeasedAttemptWithoutProofOrUnderAnotherLease_ReturnsFalse(
        bool ownLease,
        bool proof
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var peer = host.Services.CreateAsyncScope();
        var secondWorker = peer.ServiceProvider.GetRequiredService<IScimPushStore>();
        var journey = await ArrangeCapacityAsync(
            host,
            secondWorker,
            ownLease
                ? 2
                : 3,
            cancellationToken);

        var lease = ownLease
            ? Arranged(journey.Attempt)
                .Lease
            : "another";

        // Act
        var recovered = await secondWorker.RecoverAsync(
            journey.Feed,
            s_sharedCapacity,
            journey.FirstId,
            lease,
            (_, _, _, _) => Task.FromResult(proof),
            cancellationToken);

        // Assert
        Assert.False(recovered);
    }

    [Fact]
    public async Task Finish_TransientResultWithARetryTime_PersistsTheScheduleForEveryWorker()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var peer = host.Services.CreateAsyncScope();
        var secondWorker = peer.ServiceProvider.GetRequiredService<IScimPushStore>();
        var journey = await ArrangeCapacityAsync(host, secondWorker, 4, cancellationToken);
        var retry = host
            .Clock
            .GetUtcNow()
            .AddMinutes(12);

        // Act
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_sharedCapacity,
            Arranged(journey.Attempt),
            ScimPushResult.Transient,
            retry,
            cancellationToken);

        var state = await secondWorker.InspectAsync(journey.Feed, journey.FirstId, cancellationToken);
        var early = await host.Pushes.BeginAsync(journey.Feed, s_sharedCapacity, cancellationToken);
        var unchanged = await host.Pushes.InspectAsync(journey.Feed, journey.FirstId, cancellationToken);

        // Assert
        Assert.NotNull(state);
        Assert.Null(state.ActiveLease);
        Assert.Equal(1, state.Attempts);
        Assert.Equal("r1", state.PolicyRevision);
        Assert.InRange(Assert.NotNull(state.Jitter), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Assert.Equal(retry + state.Jitter, state.Next);
        Assert.Null(early);
        Assert.Equal(state, unchanged);
    }

    [Fact]
    public async Task Begin_OtherFeedAfterTheSharedCapacityWasReleased_ReturnsAnAttempt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var peer = host.Services.CreateAsyncScope();
        var secondWorker = peer.ServiceProvider.GetRequiredService<IScimPushStore>();
        var journey = await ArrangeCapacityAsync(host, secondWorker, 5, cancellationToken);

        // Act
        var free = await secondWorker.BeginAsync(journey.Second, s_sharedCapacity, cancellationToken);

        // Assert
        Assert.NotNull(free);
    }

    [Fact]
    public async Task Begin_SameEventAfterItsRetryTime_StartsTheSecondAttemptUnderANewLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var peer = host.Services.CreateAsyncScope();
        var secondWorker = peer.ServiceProvider.GetRequiredService<IScimPushStore>();
        var journey = await ArrangeCapacityAsync(host, secondWorker, 6, cancellationToken);

        // Act
        var retried = await secondWorker.BeginAsync(journey.Feed, s_sharedCapacity, cancellationToken);

        // Assert
        Assert.NotNull(retried);
        Assert.Equal(journey.FirstId, retried.Item.Id);
        Assert.Equal(2, retried.Number);
        Assert.NotEqual(
            Arranged(journey.Attempt)
                .Lease,
            retried.Lease);
    }

    [Fact]
    public async Task Finish_FirstAttemptAfterTheRetryStarted_KeepsTheLeaseOfTheRetry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var peer = host.Services.CreateAsyncScope();
        var secondWorker = peer.ServiceProvider.GetRequiredService<IScimPushStore>();
        var journey = await ArrangeCapacityAsync(host, secondWorker, 7, cancellationToken);
        var retried = Arranged(journey.Retried);

        // Act
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_sharedCapacity,
            Arranged(journey.Attempt),
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        var state = await host.Pushes.InspectAsync(journey.Feed, journey.FirstId, cancellationToken);
        await secondWorker.FinishAsync(
            journey.Feed,
            s_sharedCapacity,
            retried,
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(
            retried.Lease,
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .ActiveLease);
    }

    /// <summary>
    /// Grants two transmit feeds that share one push capacity, publishes one event to each and runs the stages up
    /// to <paramref name="steps" /> in their fixed order. Steps 1 and 2 run the same first stage.
    /// </summary>
    private static async Task<CapacityJourney> ArrangeCapacityAsync(
        SetHost host,
        IScimPushStore secondWorker,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var journey = new CapacityJourney
        {
            Feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed,
            Second = (await host.GrantAsync("distinct", ScimSetFeedOperation.Transmit, cancellationToken)).Feed,
            FirstId = await host.PublishAsync("account", "action", "/Users/1", cancellationToken),
        };

        await host.PublishAsync("distinct", "action2", "/Users/2", cancellationToken);
        (int From, Func<SetHost, IScimPushStore, CapacityJourney, CancellationToken, Task> Stage)[] stages =
        [
            (1, TakeTheSharedCapacityAsync),
            (3, RecoverWithoutProofAsync),
            (4, RecoverUnderAnotherLeaseAsync),
            (5, FinishTransientlyAsync),
            (6, FreeTheCapacityThroughTheSecondFeedAsync),
            (7, BeginTheDueRetryAsync),
        ];

        foreach (var (_, stage) in stages.TakeWhile(entry => entry.From <= steps))
        {
            await stage(host, secondWorker, journey, cancellationToken);
        }

        return journey;
    }

    private static async Task TakeTheSharedCapacityAsync(
        SetHost host,
        IScimPushStore secondWorker,
        CapacityJourney journey,
        CancellationToken cancellationToken
    )
    {
        journey.Attempt = Arranged(await host.Pushes.BeginAsync(journey.Feed, s_sharedCapacity, cancellationToken));
        Arranged(
            await secondWorker.BeginAsync(journey.Second, s_sharedCapacity, cancellationToken) is null,
            "the shared capacity is taken");

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        Arranged(
            await secondWorker.BeginAsync(journey.Second, s_sharedCapacity, cancellationToken) is null,
            "the shared capacity stays taken");
    }

    private static async Task RecoverWithoutProofAsync(
        SetHost host,
        IScimPushStore secondWorker,
        CapacityJourney journey,
        CancellationToken cancellationToken
    ) => Arranged(
        !await secondWorker.RecoverAsync(
            journey.Feed,
            s_sharedCapacity,
            journey.FirstId,
            journey.TakenAttempt.Lease,
            (_, _, _, _) => Task.FromResult(false),
            cancellationToken),
        "recovery without proof was refused");

    private static async Task RecoverUnderAnotherLeaseAsync(
        SetHost host,
        IScimPushStore secondWorker,
        CapacityJourney journey,
        CancellationToken cancellationToken
    ) => Arranged(
        !await secondWorker.RecoverAsync(
            journey.Feed,
            s_sharedCapacity,
            journey.FirstId,
            "another",
            (_, _, _, _) => Task.FromResult(true),
            cancellationToken),
        "recovery under another lease was refused");

    private static async Task FinishTransientlyAsync(
        SetHost host,
        IScimPushStore secondWorker,
        CapacityJourney journey,
        CancellationToken cancellationToken
    )
    {
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_sharedCapacity,
            journey.TakenAttempt,
            ScimPushResult.Transient,
            host
                .Clock
                .GetUtcNow()
                .AddMinutes(12),
            cancellationToken);

        Arranged(
            await host.Pushes.BeginAsync(journey.Feed, s_sharedCapacity, cancellationToken) is null,
            "the retry is not due");
    }

    private static async Task FreeTheCapacityThroughTheSecondFeedAsync(
        SetHost host,
        IScimPushStore secondWorker,
        CapacityJourney journey,
        CancellationToken cancellationToken
    )
    {
        var free = Arranged(await secondWorker.BeginAsync(journey.Second, s_sharedCapacity, cancellationToken));
        await secondWorker.FinishAsync(
            journey.Second,
            s_sharedCapacity,
            free,
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        host.Clock.Advance(TimeSpan.FromMinutes(13));
    }

    private static async Task BeginTheDueRetryAsync(
        SetHost host,
        IScimPushStore secondWorker,
        CapacityJourney journey,
        CancellationToken cancellationToken
    ) => journey.Retried = Arranged(await secondWorker.BeginAsync(journey.Feed, s_sharedCapacity, cancellationToken));

    private sealed class CapacityJourney
    {
        internal required ScimSetFeed Feed { get; init; }
        internal required ScimSetFeed Second { get; init; }
        internal required string FirstId { get; init; }
        internal ScimPushAttempt? Attempt { get; set; }
        internal ScimPushAttempt? Retried { get; set; }

        internal ScimPushAttempt TakenAttempt => Attempt
            ?? throw new InvalidOperationException("The shared capacity was not taken yet.");
    }
}
