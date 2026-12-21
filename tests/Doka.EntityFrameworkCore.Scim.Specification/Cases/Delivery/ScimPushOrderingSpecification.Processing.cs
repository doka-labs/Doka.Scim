using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ProcessAsync_SecondProcessorRacingForTheSameItem_ProcessesItOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Received;
        await race
            .Arrangement
            .ServiceProvider
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, true, item, PushLab.Digest, cancellationToken);

        var processed = new ConcurrentQueue<string>();

        Task<bool> ProcessAsync(
            IServiceProvider services,
            string revision
        ) => services
            .GetRequiredService<IScimSetProcessingStore>()
            .ProcessAsync(
                feed,
                item.Id,
                (_, _) =>
                {
                    processed.Enqueue(revision);

                    return Task.FromResult(new ScimSetProcessingProof(revision));
                },
                cancellationToken);

        // Act
        var outcomes = await race.RunAsync(
            services => ProcessAsync(services, "first"),
            services => ProcessAsync(services, "second"));

        // Assert
        var evidence = await race
            .Arrangement
            .ServiceProvider
            .GetRequiredService<IScimSetProcessingStore>()
            .EvidenceAsync(feed, true, item.Id, TimeSpan.FromDays(1), cancellationToken);

        Assert.Equal((true, false), outcomes);
        Assert.Equal(["first"], processed);
        Assert.Equal("first", evidence?.ResultRevision);
    }
}
