using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdapterSpecification<TServer>
{
    private const string FirstItem = "signed-first";
    private const string ReplayItem = "signed-replay";

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_FirstSignedEffect_ReturnsItsItemId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var receipts = AcceptanceStore(scope);

        // Act
        var accepted = await AcceptEffectAsync(receipts, FirstItem, cancellationToken);

        // Assert
        Assert.Equal(FirstItem, accepted);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_ReplayUnderAnotherItemId_ReturnsTheFirstItemId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using (var first = host.CreateScope())
        {
            await AcceptEffectAsync(AcceptanceStore(first), FirstItem, cancellationToken);
        }

        await using var scope = host.CreateScope();
        var receipts = AcceptanceStore(scope);

        // Act
        var accepted = await AcceptEffectAsync(receipts, ReplayItem, cancellationToken);

        // Assert
        Assert.Equal(FirstItem, accepted);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_AcceptedEffectAndItsReplay_DeliversOnlyTheFirstItem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        foreach (var item in new[] { FirstItem, ReplayItem })
        {
            await using var acceptance = host.CreateScope();
            await AcceptEffectAsync(AcceptanceStore(acceptance), item, cancellationToken);
        }

        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimSetStore>();

        // Act
        var delivery = await store.DeliverAsync(
            ScimAdapterValues.EffectFeed,
            2,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken);

        // Assert
        Assert.Equal(
            FirstItem,
            Assert.Single(delivery.Items)
                .Id);
    }

    private static IScimLifecycleAcceptanceStore AcceptanceStore(
        AsyncServiceScope scope
    ) => scope.ServiceProvider.GetRequiredService<IScimSetStore>() as IScimLifecycleAcceptanceStore
        ?? throw new InvalidOperationException("The SET store of the adapter does not accept lifecycle effects.");

    private static Task<string> AcceptEffectAsync(
        IScimLifecycleAcceptanceStore receipts,
        string itemId,
        CancellationToken cancellationToken
    ) => receipts.AcceptAsync(
        ScimAdapterValues.EffectFeed,
        ScimAdapterValues.Effect,
        new ScimSetItem(itemId, [1], 1, ScimAdapterValues.Effect.SubjectUri, ScimAdapterValues.Effect.Operation),
        new string('A', 64),
        cancellationToken);
}
