using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task Begin_TwoEventsThatRequireEachOther_ReturnsNoAttemptAndKeepsBothWaiting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var cycle = await ArrangeCycleAsync(host, 0, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(cycle.Feed, s_receiverPolicy, cancellationToken);
        var first = await host.Pushes.InspectAsync(cycle.Feed, cycle.A, cancellationToken);
        var second = await host.Pushes.InspectAsync(cycle.Feed, cycle.B, cancellationToken);

        // Assert
        Assert.Null(attempt);
        Assert.True(
            Assert.IsType<ScimPushState>(first, exactMatch: false)
                .WaitingForPrerequisite);

        Assert.True(
            Assert.IsType<ScimPushState>(second, exactMatch: false)
                .WaitingForPrerequisite);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApplyOrderProof_ProofBoundToAnotherIncarnationOrAnotherEvent_ReturnsFalse(
        bool otherIncarnation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var cycle = await ArrangeCycleAsync(
            host,
            otherIncarnation
                ? 1
                : 2,
            cancellationToken);

        var (feed, observed) = otherIncarnation
            ? (cycle.Feed with { Incarnation = "elsewhere" }, cycle.A)
            : (cycle.Feed, cycle.B);

        // Act
        var applied = await host.Pushes.ApplyOrderProofAsync(feed, observed, cycle.Proof, cancellationToken);

        // Assert
        Assert.False(applied);
    }

    [Fact]
    public async Task ApplyOrderProof_ProofScopedToTheFeedAndEvent_ReturnsTrue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var cycle = await ArrangeCycleAsync(host, 3, cancellationToken);

        // Act
        var applied = await host.Pushes.ApplyOrderProofAsync(cycle.Feed, cycle.A, cycle.Proof, cancellationToken);

        // Assert
        Assert.True(applied);
    }

    [Fact]
    public async Task Begin_OneEventOfACycleProvenReceived_OffersOnlyThatEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var cycle = await ArrangeCycleAsync(host, 4, cancellationToken);

        // Act
        var one = await host.Pushes.BeginAsync(cycle.Feed, s_receiverPolicy, cancellationToken);
        var held = await host.Pushes.BeginAsync(cycle.Feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            cycle.A,
            Assert.IsType<ScimPushAttempt>(one)
                .Item.Id);

        Assert.Null(held);
    }

    [Fact]
    public async Task Begin_ProvenEventOfACycleConfirmed_OffersTheOtherEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var cycle = await ArrangeCycleAsync(host, 5, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(cycle.Feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            cycle.B,
            Assert.IsType<ScimPushAttempt>(attempt, exactMatch: false)
                .Item.Id);
    }

    private static async Task<Cycle> ArrangeCycleAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var first = SignPlain(host, "/Users/A");
        var second = SignPlain(host, "/Users/B");
        var a = Assert.IsType<string>(Text(await ClaimsAsync(first, host.Key), "jti"), exactMatch: false);
        var b = Assert.IsType<string>(Text(await ClaimsAsync(second, host.Key), "jti"), exactMatch: false);
        host.Authority.Prerequisites = claims => new ScimPushPrerequisites
        {
            Events =
            [
                Text(claims, "jti") == a
                    ? b
                    : a,
            ],
        };

        await host.Feeds.PublishAsync(host.Actor, "account", first, cancellationToken);
        await host.Feeds.PublishAsync(host.Actor, "account", second, cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var cycle = new Cycle
        {
            A = a,
            B = b,
            Feed = feed,
            Proof = (binding, observed, _) => Task.FromResult(
                binding == feed && observed == a
                    ? new ScimPushOrderEvidence
                    {
                        EvidenceId = Guid.NewGuid(),
                        Satisfied = new ScimPushPrerequisites { Events = [b] },
                    }
                    : null),
        };

        if (steps < 1)
        {
            return cycle;
        }

        Arranged(
            await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken) is null,
            "the cycle offers nothing");

        if (steps < 2)
        {
            return cycle;
        }

        Arranged(
            !await host.Pushes.ApplyOrderProofAsync(
                feed with { Incarnation = "elsewhere" },
                a,
                cycle.Proof,
                cancellationToken),
            "the proof for another incarnation was refused");

        if (steps < 3)
        {
            return cycle;
        }

        Arranged(
            !await host.Pushes.ApplyOrderProofAsync(feed, b, cycle.Proof, cancellationToken),
            "the proof for the other event was refused");

        if (steps < 4)
        {
            return cycle;
        }

        Arranged(
            await host.Pushes.ApplyOrderProofAsync(feed, a, cycle.Proof, cancellationToken),
            "the scoped proof was applied");

        if (steps < 5)
        {
            return cycle;
        }

        var one = Arranged(await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken));
        Arranged(
            await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken) is null,
            "the other event is held");

        await host.Pushes.FinishAsync(feed, s_receiverPolicy, one, ScimPushResult.Confirmed, null, cancellationToken);

        return cycle;
    }

    private static string SignPlain(
        SetHost host,
        string subject
    ) => ScimSetCodec.Sign(
        "issuer",
        "audience",
        null,
        subject,
        ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
        host.Clock.GetUtcNow(),
        new SigningCredentials(host.Key, "ES256"));

    private sealed class Cycle
    {
        internal required string A { get; init; }
        internal required string B { get; init; }
        internal required ScimSetFeed Feed { get; init; }

        internal required Func<ScimSetFeed, string, CancellationToken, Task<ScimPushOrderEvidence?>> Proof
        {
            get;
            init;
        }
    }
}
