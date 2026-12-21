using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_ActivePublisher_PreparesThePublication(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var publisher = new CountingPublisher(true);
        var store = new EfScimStore<HostContext>(
            rig.Db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            publishers: [publisher]);

        // Act
        await store.CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("IT", "g-p1"), TestCancellationToken);

        // Assert
        Assert.Equal(1, publisher.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_InactivePublisher_LeavesItUncalled(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var publisher = new CountingPublisher(false);
        var store = new EfScimStore<HostContext>(
            rig.Db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            publishers: [publisher]);

        // Act
        await store.CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("IT", "g-p2"), TestCancellationToken);

        // Assert
        Assert.Equal(0, publisher.Calls);
    }

    /// <summary>A publisher that prepares nothing and counts how often the writer asked it.</summary>
    private sealed class CountingPublisher : IScimPublicationPreparer
    {
        internal CountingPublisher(
            bool active
        )
        {
            IsActive = active;
        }

        internal int Calls { get; private set; }

        public bool IsActive { get; }

        public Task<IReadOnlyList<ScimPreparedPublication>> PrepareAsync(
            ScimPublicationChange change,
            ScimPublicationState state,
            CancellationToken cancellationToken
        )
        {
            Calls++;

            return Task.FromResult<IReadOnlyList<ScimPreparedPublication>>([]);
        }
    }
}
