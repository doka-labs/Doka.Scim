using System.Threading.Channels;
using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly ScimPushPolicy s_lastSlot = new("install", "shared", "one")
    {
        ReceiverLimit = 1,
        InstallationLimit = 2,
    };

    [Fact]
    public async Task SendNext_ConcurrentRequestsAtTheReceiverAndInstallationLimits_HoldsFurtherFeedsBack()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = ArrangeHeldReceiver(host, release, cancellationToken);
        await using var other = host.SecondPublisher();
        var burst = new HeldBurst();

        // Act
        try
        {
            await burst.RunAsync(host, other, arrived, cancellationToken);
        }
        finally
        {
            release.TrySetResult();
        }

        var results = await Task.WhenAll(burst.Calls);

        // Assert
        Assert.Equal(HeldBurst.Feeds.Select(feed => "/Events/" + feed + "/Push"), burst.Arrivals);
        Assert.False(burst.OverflowSent);
        Assert.All(burst.CompletedWhileHeld, Assert.False);
        Assert.False(burst.OtherReceiverSent);
        Assert.False(burst.ArrivalBeyondTheLimit);
        Assert.All(results, Assert.True);
    }

    [Fact]
    public async Task SendNext_FeedHeldBackAtTheInstallationLimitAfterTheRequestsCompleted_SendsItsEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = ArrangeHeldReceiver(host, release, cancellationToken);
        await using var other = host.SecondPublisher();
        var burst = new HeldBurst();
        try
        {
            await burst.RunAsync(host, other, arrived, cancellationToken);
        }
        finally
        {
            release.TrySetResult();
        }

        Arranged(!burst.OtherReceiverSent, "the other receiver was held back");
        Arranged((await Task.WhenAll(burst.Calls)).All(sent => sent), "every held request was sent");

        // Act
        var sent = await HeldBurst.SendAsync(other, host.Actor, "different-receiver", cancellationToken);

        // Assert
        Assert.True(sent);
    }

    [Fact]
    public async Task Begin_TwoReplicasRacingForTheLastReceiverSlot_GrantsOneWithoutHoardingAnotherReceiver()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var other = host.SecondPublisher();
        await ArrangeRaceEventsAsync(host, cancellationToken);
        var independent = (await host.GrantAsync("three", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;

        // Act
        var grants = await RaceForTheLastSlotAsync(host, other, cancellationToken);
        var elsewhere = await host.Pushes.BeginAsync(
            independent,
            s_lastSlot with { ReceiverCapacityId = "other" },
            cancellationToken);

        List<ScimPushAttempt?> blocked = [];
        foreach (var waiting in grants.Where(result => result.Attempt is null))
        {
            blocked.Add(await host.Pushes.BeginAsync(waiting.Feed, s_lastSlot, cancellationToken));
        }

        // Assert
        Assert.Single(grants, result => result.Attempt is not null);
        Assert.Single(grants, result => result.Attempt is null);
        Assert.NotNull(elsewhere);
        Assert.All(blocked, Assert.Null);
    }

    [Fact]
    public async Task Begin_WaitingReplicaAfterTheWinnerFinished_GetsTheReceiverSlot()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var other = host.SecondPublisher();
        await ArrangeRaceEventsAsync(host, cancellationToken);
        var independent = (await host.GrantAsync("three", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var grants = await RaceForTheLastSlotAsync(host, other, cancellationToken);
        var winner = grants.Single(result => result.Attempt is not null);
        var waiting = grants.Single(result => result.Attempt is null);
        Arranged(
            await host.Pushes.BeginAsync(
                independent,
                s_lastSlot with { ReceiverCapacityId = "other" },
                cancellationToken));

        Arranged(
            await host.Pushes.BeginAsync(waiting.Feed, s_lastSlot, cancellationToken) is null,
            "the waiting replica is blocked");

        await host.Pushes.FinishAsync(
            winner.Feed,
            s_lastSlot,
            Arranged(winner.Attempt),
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(waiting.Feed, s_lastSlot, cancellationToken);

        // Assert
        Assert.NotNull(attempt);
    }

    private static Channel<string> ArrangeHeldReceiver(
        SetHost host,
        TaskCompletionSource release,
        CancellationToken cancellationToken
    )
    {
        var arrived = Channel.CreateUnbounded<string>();
        host.Authority.PushHandler = async http =>
        {
            await arrived.Writer.WriteAsync(
                Assert.IsType<string>(http.Request.Path.Value, exactMatch: false),
                cancellationToken);

            await release.Task.WaitAsync(cancellationToken);
            http.Response.StatusCode = 202;
        };

        host.Authority.PushPolicy = name => new ScimPushPolicy(
            "installation",
            name
                .Split('-')[0],
            "p1");

        return arrived;
    }

    private static async Task ArrangeRaceEventsAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        foreach (var alias in new[] { "one", "two", "three" })
        {
            await host.PublishAsync(alias, "action", "/Users/" + alias, cancellationToken);
        }
    }

    private static async Task<(ScimSetFeed Feed, ScimPushAttempt? Attempt)[]> RaceForTheLastSlotAsync(
        SetHost host,
        ServiceProvider other,
        CancellationToken cancellationToken
    )
    {
        var gates = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<(ScimSetFeed Feed, ScimPushAttempt? Attempt)> RaceAsync(
            IServiceProvider provider,
            string alias,
            string revision
        )
        {
            await using var consumer = provider.CreateAsyncScope();
            var feed = (await host.GrantAsync(alias, ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
            await gates.Task.WaitAsync(cancellationToken);

            return (feed, await consumer
                .ServiceProvider
                .GetRequiredService<IScimPushStore>()
                .BeginAsync(feed, s_lastSlot with { Revision = revision }, cancellationToken));
        }

        var first = RaceAsync(host.Services, "one", "old-deployment");
        var second = RaceAsync(other, "two", "new-deployment");
        gates.SetResult();

        return await Task.WhenAll(first, second);
    }

    private sealed class HeldBurst
    {
        internal static string[] Feeds { get; } = Enumerable
            .Range(0, 32)
            .Select(n => FormattableString.Invariant($"r{n / 4}-alias{n % 2}"))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal List<Task<bool>> Calls { get; } = [];
        internal List<string> Arrivals { get; } = [];
        internal bool[] CompletedWhileHeld { get; private set; } = [];
        internal bool OverflowSent { get; private set; }
        internal bool OtherReceiverSent { get; private set; }
        internal bool ArrivalBeyondTheLimit { get; private set; }

        internal static async Task<bool> SendAsync(
            IServiceProvider provider,
            ClaimsPrincipal actor,
            string feed,
            CancellationToken cancellationToken
        )
        {
            await using var scope = provider.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<ScimSetTransport>()
                .SendNextAsync(actor, feed, cancellationToken);
        }

        internal async Task RunAsync(
            SetHost host,
            ServiceProvider other,
            Channel<string> arrived,
            CancellationToken cancellationToken
        )
        {
            for (var n = 0; n < 32; n++)
            {
                var feed = Feeds[n];
                var actor = Authority.Principal(
                    n % 2 == 0
                        ? "normal"
                        : "another-tenant");

                await MakeAsync(host, actor, feed, n, cancellationToken);
                Calls.Add(
                    SendAsync(
                        n % 2 == 0
                            ? host.Services
                            : other,
                        actor,
                        feed,
                        cancellationToken));

                Arrivals.Add(await arrived.Reader.ReadAsync(cancellationToken));
                if (n != 3)
                {
                    continue;
                }

                await MakeAsync(host, actor, "r0-overflow", 99, cancellationToken);
                OverflowSent = await SendAsync(other, actor, "r0-overflow", cancellationToken);
            }

            CompletedWhileHeld = Calls
                .Select(task => task.IsCompleted)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            await MakeAsync(host, host.Actor, "different-receiver", 100, cancellationToken);
            OtherReceiverSent = await SendAsync(other, host.Actor, "different-receiver", cancellationToken);
            ArrivalBeyondTheLimit = arrived.Reader.TryRead(out _);
        }

        private static async Task MakeAsync(
            SetHost host,
            ClaimsPrincipal caller,
            string feed,
            int subject,
            CancellationToken cancellationToken
        )
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope
                .ServiceProvider
                .GetRequiredService<ScimSetFeedService>()
                .PublishAsync(
                    caller,
                    feed,
                    "test",
                    "/Users/" + subject,
                    ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
                    host.Clock.GetUtcNow(),
                    cancellationToken);
        }
    }
}
