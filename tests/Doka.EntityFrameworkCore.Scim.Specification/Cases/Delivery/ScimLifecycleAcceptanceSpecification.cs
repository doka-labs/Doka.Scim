using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimLifecycleAcceptanceSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimLifecycleAcceptanceSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_ParallelPublishersOfOneApplicationEffect_ReturnTheSameSet(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var acceptance = await ParallelAcceptance.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            cancellationToken);

        // Act
        var results = await acceptance.PublishTwiceAsync(cancellationToken);

        // Assert
        Assert.Equal(results[0], results[1]);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_ParallelPublishersOfOneApplicationEffect_MintOneDeliveryWithOneReceipt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var acceptance = await ParallelAcceptance.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            cancellationToken);

        // Act
        var results = await acceptance.PublishTwiceAsync(cancellationToken);

        // Assert
        var read = acceptance.Scope.ServiceProvider.GetRequiredService<IScimSetStore>();
        var delivered = await read.DeliverAsync(
            ScimLifecycleAcceptanceValues.ParallelAcceptance.Feed,
            2,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken);

        Assert.Equal(
            results[0],
            Assert.Single(delivered.Items)
                .Id);

        Assert.Equal(
            1,
            await acceptance
                .Db
                .Set<ScimLifecycleReceipt>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// A lifecycle acceptance store and one independent application effect that two publishers accept at the same
    /// moment, each with its own set id.
    /// </summary>
    private sealed class ParallelAcceptance : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _provider;

        private ParallelAcceptance(
            ScimTestDatabase database
        )
        {
            _database = database;
            var services = new ServiceCollection();
            services.AddDbContext<Host>(options => database
                .UseHost(options)
                .UseScimStore("Life_"));

            services.AddScimResourceStore<Host>();
            _provider = services.BuildServiceProvider();
            Scope = _provider.CreateAsyncScope();
            Db = Scope.ServiceProvider.GetRequiredService<Host>();
        }

        internal AsyncServiceScope Scope { get; }

        internal Host Db { get; }

        public async ValueTask DisposeAsync()
        {
            await Scope.DisposeAsync();
            await _provider.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<ParallelAcceptance> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
            var acceptance = new ParallelAcceptance(database);
            await acceptance
                .Db
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(cancellationToken);

            return acceptance;
        }

        /// <summary>Lets two publishers accept the effect after both are ready and returns their set ids.</summary>
        internal async Task<string[]> PublishTwiceAsync(
            CancellationToken cancellationToken
        )
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = AcceptAsync("one", start.Task, cancellationToken);
            var second = AcceptAsync("two", start.Task, cancellationToken);
            start.SetResult();

            return await Task.WhenAll(first, second);
        }

        private async Task<string> AcceptAsync(
            string id,
            Task start,
            CancellationToken cancellationToken
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IScimSetStore>() as IScimLifecycleAcceptanceStore
                ?? throw new InvalidOperationException("The set store accepts no lifecycle effects.");

            await start;

            return await store.AcceptAsync(
                ScimLifecycleAcceptanceValues.ParallelAcceptance.Feed,
                ScimLifecycleAcceptanceValues.ParallelAcceptance.Effect,
                new ScimSetItem(
                    id,
                    [1, 2, 3],
                    3,
                    ScimLifecycleAcceptanceValues.ParallelAcceptance.Effect.SubjectUri,
                    ScimLifecycleAcceptanceValues.ParallelAcceptance.Effect.Operation),
                new string('A', 64),
                cancellationToken);
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
