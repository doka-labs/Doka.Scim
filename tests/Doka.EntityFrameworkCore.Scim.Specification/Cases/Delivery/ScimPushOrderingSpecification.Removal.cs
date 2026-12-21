using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task StageAsync_FeedRemovalAfterAReleasedBlockedDelete_Throws409(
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
        await store.StageAsync(
            feed,
            false,
            ScimPushOrderingValues.PushLab.Independent,
            PushLab.Digest,
            cancellationToken);

        await AddBlockAsync(services.GetRequiredService<ScimAdapterContext>(), feed, "DELETE", cancellationToken);
        var block = Assert.Single(await store.BlocksAsync(feed, 2, null, cancellationToken));
        var replacement = new ScimPreparedPublication(
            feed,
            "released",
            [7],
            PushLab.Digest,
            null,
            [],
            block.Agreement);

        if (!await store.ReleaseBlockAsync(feed, block, replacement, cancellationToken))
        {
            throw new InvalidOperationException("The blocked delete of the arrangement was not released.");
        }

        // Act
        var error = await Record.ExceptionAsync(() => store.StageAsync(
            feed,
            false,
            ScimPushOrderingValues.PushLab.Removal,
            PushLab.Digest,
            cancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    // WHY: The delete is held after it took its place in the feed and before its commit. A feed removal decided
    // meanwhile must not commit behind it: either one unit fails, or the removal takes the earlier place.
    [Theory]
    [DatabaseLines]
    public async Task StageAsync_FeedRemovalWhileADeleteOfTheSubjectIsUncommitted_NeverFollowsTheDelete(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(
            database,
            "INSERT",
            "ScimSecurityEventDeliveries",
            cancellationToken);

        var services = race.Arrangement.ServiceProvider;
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await services
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, ScimPushOrderingValues.PushLab.Independent, PushLab.Digest, cancellationToken);

        async Task<Exception?> StageAsync(
            IServiceProvider worker,
            ScimSetItem item
        ) => await Record.ExceptionAsync(() => worker
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, item, PushLab.Digest, cancellationToken));

        var deletion = ScimPushOrderingValues.PushLab.Deletion;
        var removal = ScimPushOrderingValues.PushLab.Removal;

        // Act
        var (deleted, removed) = await race.RunAsync(
            worker => StageAsync(worker, deletion),
            worker => StageAsync(worker, removal));

        // Assert
        var stages = await services
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Id == deletion.Id || row.Id == removal.Id)
            .ToDictionaryAsync(row => row.Id, row => row.Stage, cancellationToken);

        Assert.True(deleted is not null || removed is not null || stages[removal.Id] < stages[deletion.Id]);
        Assert.False(deleted is not null && removed is not null);
    }
}
