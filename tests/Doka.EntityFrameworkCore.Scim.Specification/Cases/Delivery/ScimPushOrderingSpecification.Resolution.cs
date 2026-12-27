using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task FinishAsync_SecondReportOfTheSameAttempt_KeepsTheFirstOutcome(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var services = race.Arrangement.ServiceProvider;
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var policy = ScimPushOrderingValues.PushLab.Policy;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await services
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, item, PushLab.Digest, cancellationToken);

        var attempt = await services
            .GetRequiredService<IScimPushStore>()
            .BeginAsync(feed, policy, cancellationToken);

        Assert.NotNull(attempt);

        // Act
        await race.RunAsync(
            confirming => Completed(
                confirming
                    .GetRequiredService<IScimPushStore>()
                    .FinishAsync(feed, policy, attempt, ScimPushResult.Confirmed, null, cancellationToken)),
            reporting => Completed(
                reporting
                    .GetRequiredService<IScimPushStore>()
                    .FinishAsync(feed, policy, attempt, ScimPushResult.Unknown, null, cancellationToken)));

        // Assert
        var state = await services
            .GetRequiredService<IScimPushStore>()
            .InspectAsync(feed, item.Id, cancellationToken);

        // WHY: An engine without locking reads may end either report and run it again after the other one. The later
        // confirmation then stands beside the unknown outcome.
        ScimPushResult?[] first = ScimDecisionGate.HasLockingReads(database)
            ? [ScimPushResult.Confirmed]
            : [ScimPushResult.Confirmed, ScimPushResult.Unknown];

        Assert.Contains(state?.Outcome, first);
        Assert.Equal((null, true), (state?.ActiveLease, state?.Acknowledged is not null));
    }

    [Theory]
    [DatabaseLines]
    public async Task FinishAsync_SerializationConflictOnce_StoresTheReportInTheSecondAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var conflict = new ScimFirstCommandFailure(
            command => ScimDecisionGate.IsStatement(command, "UPDATE", "ScimSecurityEventDeliveries"),
            () => new ScimSerializationConflict()) { Armed = false };

        await using var host = await ScimAdapterHost.StartAsync(
            database,
            _ => { },
            options => options.AddInterceptors(conflict),
            cancellationToken);

        await using var scope = host.CreateScope();
        var pushes = scope.ServiceProvider.GetRequiredService<IScimPushStore>();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var policy = ScimPushOrderingValues.PushLab.Policy;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await scope
            .ServiceProvider
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, item, PushLab.Digest, cancellationToken);

        var attempt = await pushes.BeginAsync(feed, policy, cancellationToken);
        Assert.NotNull(attempt);
        conflict.Armed = true;

        // Act
        await pushes.FinishAsync(feed, policy, attempt, ScimPushResult.Confirmed, null, cancellationToken);

        // Assert
        var state = await pushes.InspectAsync(feed, item.Id, cancellationToken);
        Assert.Equal(2, conflict.Matches);
        Assert.Equal(
            (ScimPushResult.Confirmed, null, false, true),
            (state?.Outcome, state?.ActiveLease, state?.Blocked, state?.Acknowledged is not null));
    }

    [Theory]
    [DatabaseLines]
    public async Task ResumeAsync_RacingTheEndOfTheBlockedItem_LeavesTheItemEnded(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var services = race.Arrangement.ServiceProvider;
        var pushes = services.GetRequiredService<IScimPushStore>();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var policy = ScimPushOrderingValues.PushLab.Policy;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await services
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, item, PushLab.Digest, cancellationToken);

        var attempt = await pushes.BeginAsync(feed, policy, cancellationToken);
        Assert.NotNull(attempt);
        await pushes.FinishAsync(feed, policy, attempt, ScimPushResult.Blocked, null, cancellationToken);

        // Act
        var outcomes = await race.RunAsync(
            ending => ending
                .GetRequiredService<IScimSetTerminationStore>()
                .EndAsync(feed, Termination(item), cancellationToken),
            resuming => resuming
                .GetRequiredService<IScimPushStore>()
                .ResumeAsync(
                    feed,
                    item.Id,
                    policy,
                    (_, _, _, _) => Task.FromResult<Guid?>(Guid.NewGuid()),
                    cancellationToken));

        // Assert
        var evidence = await services
            .GetRequiredService<IScimSetProcessingStore>()
            .EvidenceAsync(feed, false, item.Id, TimeSpan.FromDays(1), cancellationToken);

        var state = await pushes.InspectAsync(feed, item.Id, cancellationToken);

        // WHY: An engine without locking reads may let the resumption commit first; the end then follows it.
        Assert.True(outcomes.First);
        Assert.Equal((true, !outcomes.Second), (evidence?.Ended is not null, state?.Blocked));
        if (ScimDecisionGate.HasLockingReads(database))
        {
            Assert.False(outcomes.Second);
        }
    }
}
