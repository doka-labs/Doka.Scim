using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task EndAsync_RacingTheLeaseOfTheSameItem_KeepsTheLeasedItemUnended(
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
        var item = ScimPushOrderingValues.PushLab.Independent;
        await services
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, item, PushLab.Digest, cancellationToken);

        // Act
        var (attempt, ended) = await race.RunAsync(
            leasing => leasing
                .GetRequiredService<IScimPushStore>()
                .BeginAsync(feed, ScimPushOrderingValues.PushLab.Policy, cancellationToken),
            ending => ending
                .GetRequiredService<IScimSetTerminationStore>()
                .EndAsync(feed, Termination(item), cancellationToken));

        // Assert
        var evidence = await services
            .GetRequiredService<IScimSetProcessingStore>()
            .EvidenceAsync(feed, false, item.Id, TimeSpan.FromDays(1), cancellationToken);

        var state = await services
            .GetRequiredService<IScimPushStore>()
            .InspectAsync(feed, item.Id, cancellationToken);

        Assert.Equal(item.Id, attempt?.Item.Id);
        Assert.False(ended);
        Assert.Equal((null, null, true), (evidence?.Ended, evidence?.TerminationRevision, evidence?.OriginalPresent));
        Assert.Equal(attempt?.Lease, state?.ActiveLease);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfirmAsync_AcknowledgmentRacingTheEndOfTheItem_RecordsItAsLate(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var services = race.Arrangement.ServiceProvider;
        var store = services.GetRequiredService<IScimSetStore>();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await store.StageAsync(feed, false, item, PushLab.Digest, cancellationToken);
        await store.PollAsync(
            feed,
            ScimSetPoll.Read("{\"returnImmediately\":true}"u8.ToArray()),
            1,
            1024,
            _ => "delivered",
            cancellationToken);

        var acknowledgment = ScimSetPoll.Read(JsonSerializer.SerializeToUtf8Bytes(new { ack = new[] { item.Id } }));

        // Act
        var (ended, _) = await race.RunAsync(
            ending => ending
                .GetRequiredService<IScimSetTerminationStore>()
                .EndAsync(feed, Termination(item), cancellationToken),
            confirming => Completed(
                confirming
                    .GetRequiredService<IScimSetStore>()
                    .ConfirmAsync(feed, acknowledgment, cancellationToken)));

        // Assert
        var evidence = await services
            .GetRequiredService<IScimSetProcessingStore>()
            .EvidenceAsync(feed, false, item.Id, TimeSpan.FromDays(1), cancellationToken);

        Assert.True(ended);
        Assert.Equal(
            (false, true, true),
            (evidence?.Acknowledged is not null, evidence?.Ended is not null, evidence?.LateAcknowledged is not null));
    }

    private static ScimSetTermination Termination(
        ScimSetItem item
    ) => new(item.Id, "contract", "verified", "reconcile");

    /// <summary>Awaits a unit without a result, so a race can run it as one of its two units.</summary>
    private static async Task<bool> Completed(
        Task unit
    )
    {
        await unit;

        return true;
    }
}
