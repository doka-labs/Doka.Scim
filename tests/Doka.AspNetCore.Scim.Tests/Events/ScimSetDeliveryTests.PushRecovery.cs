namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly ScimPushPolicy s_replayPolicy = new("install", "physical", "one")
    {
        ReplayUnknownOutcome = true,
    };

    [Fact]
    public async Task Recover_LeasedAttemptWithProofAfterTheLeaseAged_ReturnsTrue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var journey = await ArrangeLateAcknowledgmentAsync(host, 0, cancellationToken);

        // Act
        var first = await host.Pushes.BeginAsync(journey.Feed, s_replayPolicy, cancellationToken);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var recovered = await host.Pushes.RecoverAsync(
            journey.Feed,
            s_replayPolicy,
            journey.Id,
            first?.Lease ?? string.Empty,
            (_, _, _, _) => Task.FromResult(true),
            cancellationToken);

        // Assert
        Assert.IsType<ScimPushAttempt>(first);
        Assert.True(recovered);
    }

    [Fact]
    public async Task Begin_EventWhoseLeaseWasRecovered_StartsAReplacementAttempt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var journey = await ArrangeLateAcknowledgmentAsync(host, 1, cancellationToken);

        // Act
        var replacement = await host.Pushes.BeginAsync(journey.Feed, s_replayPolicy, cancellationToken);

        // Assert
        Assert.IsType<ScimPushAttempt>(replacement);
    }

    [Fact]
    public async Task Finish_ConfirmationUnderALeaseThatWasNeverIssued_DoesNotAcknowledgeTheEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var journey = await ArrangeLateAcknowledgmentAsync(host, 2, cancellationToken);

        // Act
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_replayPolicy,
            Arranged(journey.First) with
            {
                Lease = Guid
                    .NewGuid()
                    .ToString("N"),
            },
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        var state = await host.Pushes.InspectAsync(journey.Feed, journey.Id, cancellationToken);

        // Assert
        Assert.Null(
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .Acknowledged);
    }

    [Fact]
    public async Task Finish_LateConfirmationOfTheRecoveredAttempt_AcknowledgesWithoutReleasingTheReplacement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var journey = await ArrangeLateAcknowledgmentAsync(host, 3, cancellationToken);

        // Act
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_replayPolicy,
            Arranged(journey.First),
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        var state = await host.Pushes.InspectAsync(journey.Feed, journey.Id, cancellationToken);

        // Assert
        Assert.NotNull(
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .Acknowledged);

        Assert.Equal(
            Arranged(journey.Replacement)
                .Lease,
            state.ActiveLease);
    }

    [Fact]
    public async Task Finish_ReplacementAttemptWithAnUnknownOutcomeAfterTheAcknowledgment_ReleasesItsLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var journey = await ArrangeLateAcknowledgmentAsync(host, 4, cancellationToken);

        // Act
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_replayPolicy,
            Arranged(journey.Replacement),
            ScimPushResult.Unknown,
            null,
            cancellationToken);

        var state = await host.Pushes.InspectAsync(journey.Feed, journey.Id, cancellationToken);

        // Assert
        Assert.Null(
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .ActiveLease);
    }

    [Fact]
    public async Task Terminate_EventWhoseLeaseWasRecovered_ReturnsTrue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var journey = await ArrangeLateAcknowledgmentAsync(host, 6, cancellationToken);

        // Act
        var ended = await TerminateRecoveredAsync(host, journey.Id, cancellationToken);

        // Assert
        Assert.True(ended);
    }

    [Fact]
    public async Task Finish_LateConfirmationOfAnEndedEvent_RecordsOnlyALateAcknowledgment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var journey = await ArrangeLateAcknowledgmentAsync(host, 7, cancellationToken);

        // Act
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_replayPolicy,
            Arranged(journey.First),
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", false, journey.Id, cancellationToken);

        // Assert
        Assert.Null(
            Assert.IsType<ScimSetEvidence>(evidence, exactMatch: false)
                .Acknowledged);

        Assert.NotNull(evidence.LateAcknowledged);
        Assert.NotNull(evidence.Ended);
    }

    private static Task<bool> TerminateRecoveredAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    ) => host.Feeds.TerminateAsync(
        host.Actor,
        "account",
        id,
        (_, _, _) => Task.FromResult<ScimSetTermination?>(new ScimSetTermination(id, "r2", "verified", "reconcile")),
        cancellationToken);

    private static async Task<LateAcknowledgment> ArrangeLateAcknowledgmentAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var journey = new LateAcknowledgment
        {
            Feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed,
            Id = await host.PublishAsync("account", "action", "/Users/B", cancellationToken),
        };

        if (steps < 1)
        {
            return journey;
        }

        await ArrangeRecoveredLeaseAsync(host, journey, cancellationToken);
        if (steps < 2)
        {
            return journey;
        }

        journey.Replacement = Arranged(await host.Pushes.BeginAsync(journey.Feed, s_replayPolicy, cancellationToken));
        if (steps < 3)
        {
            return journey;
        }

        var first = Arranged(journey.First);
        await host.Pushes.FinishAsync(
            journey.Feed,
            s_replayPolicy,
            first with
            {
                Lease = Guid
                    .NewGuid()
                    .ToString("N"),
            },
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        if (steps < 4)
        {
            return journey;
        }

        await host.Pushes.FinishAsync(
            journey.Feed,
            s_replayPolicy,
            first,
            ScimPushResult.Confirmed,
            null,
            cancellationToken);

        if (steps < 5)
        {
            return journey;
        }

        await host.Pushes.FinishAsync(
            journey.Feed,
            s_replayPolicy,
            Arranged(journey.Replacement),
            ScimPushResult.Unknown,
            null,
            cancellationToken);

        if (steps < 6)
        {
            return journey;
        }

        journey.Id = await host.PublishAsync("account", "action", "/Users/A", cancellationToken);
        await ArrangeRecoveredLeaseAsync(host, journey, cancellationToken);
        if (steps < 7)
        {
            return journey;
        }

        Arranged(await TerminateRecoveredAsync(host, journey.Id, cancellationToken), "the event was ended");

        return journey;
    }

    private static async Task ArrangeRecoveredLeaseAsync(
        SetHost host,
        LateAcknowledgment journey,
        CancellationToken cancellationToken
    )
    {
        var first = Arranged(await host.Pushes.BeginAsync(journey.Feed, s_replayPolicy, cancellationToken));
        journey.First = first;
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        Arranged(
            await host.Pushes.RecoverAsync(
                journey.Feed,
                s_replayPolicy,
                journey.Id,
                first.Lease,
                (_, _, _, _) => Task.FromResult(true),
                cancellationToken),
            "the lease was recovered");

        host.Clock.Advance(TimeSpan.FromMinutes(1));
    }

    private sealed class LateAcknowledgment
    {
        internal required ScimSetFeed Feed { get; init; }
        internal required string Id { get; set; }
        internal ScimPushAttempt? First { get; set; }
        internal ScimPushAttempt? Replacement { get; set; }
    }
}
