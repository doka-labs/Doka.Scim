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

        Assert.Equal((true, false), outcomes);
        Assert.Equal((true, true), (evidence?.Ended is not null, state?.Blocked));
    }
}
