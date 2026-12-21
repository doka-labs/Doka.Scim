using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_SecondWorkerRacingForTheOnlyItem_LeasesItOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var policy = ScimPushOrderingValues.PushLab.Policy with { ReceiverLimit = 4 };
        var item = ScimPushOrderingValues.PushLab.Independent;
        await race
            .Arrangement
            .ServiceProvider
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, item, PushLab.Digest, cancellationToken);

        // Act
        var (leading, racing) = await race.RunAsync(
            services => services
                .GetRequiredService<IScimPushStore>()
                .BeginAsync(feed, policy, cancellationToken),
            services => services
                .GetRequiredService<IScimPushStore>()
                .BeginAsync(feed, policy, cancellationToken));

        // Assert
        Assert.Equal([item.Id, null], new[] { leading?.Item.Id, racing?.Item.Id });
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_WorkerOfAnotherFeedRacingTheOnlyLeaseOfTheInstallation_LeavesItsItemWaiting(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(database, cancellationToken);
        var store = race.Arrangement.ServiceProvider.GetRequiredService<IScimSetStore>();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var other = feed with { FeedId = "two" };
        var policy = ScimPushOrderingValues.PushLab.Policy with
        {
            InstallationLimit = 1,
            ReceiverLimit = 4,
        };

        var item = ScimPushOrderingValues.PushLab.Independent;
        await store.StageAsync(feed, false, item, PushLab.Digest, cancellationToken);
        await store.StageAsync(other, false, item, PushLab.Digest, cancellationToken);

        // Act
        var (leading, racing) = await race.RunAsync(
            services => services
                .GetRequiredService<IScimPushStore>()
                .BeginAsync(feed, policy, cancellationToken),
            services => services
                .GetRequiredService<IScimPushStore>()
                .BeginAsync(other, policy, cancellationToken));

        // Assert
        Assert.Equal([item.Id, null], new[] { leading?.Item.Id, racing?.Item.Id });
    }
}
