using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimAdmissionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAdmissionSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task TryEnterAsync_ConcurrentEntriesThroughTwoIndependentProviders_AdmitOnlyTheSharedCapacity(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var providers = await TwoProviders.StartAsync(Server, databaseLevel, efLevel, cancellationToken);

        // Act
        var entered = await providers.RaceAsync(cancellationToken);

        // Assert
        Assert.Equal(2, entered.Length);
        Assert.Equal(2, (await providers.Second.GetOutstandingAsync(cancellationToken)).Length);
    }

    [Theory]
    [DatabaseLines]
    public async Task DisposeAsync_EveryAdmittedLease_LeavesNothingOutstanding(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var providers = await TwoProviders.StartAsync(Server, databaseLevel, efLevel, cancellationToken);
        var entered = await providers.RaceAsync(cancellationToken);

        // Act
        foreach (var lease in entered)
        {
            await lease.DisposeAsync();
        }

        // Assert
        Assert.Empty(await providers.First.GetOutstandingAsync(cancellationToken));
    }

    /// <summary>
    /// Two service providers over the same database whose admission coordinators share an installation capacity of
    /// two.
    /// </summary>
    private sealed class TwoProviders : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _first;
        private readonly ServiceProvider _second;

        private TwoProviders(
            ScimTestDatabase database
        )
        {
            _database = database;
            var services = new ServiceCollection();
            services.AddDbContext<Host>(builder => database
                .UseHost(builder)
                .UseScimStore("Scope_"));

            services.AddScimSharedAdmission<Host>();
            _first = services.BuildServiceProvider();
            _second = services.BuildServiceProvider();
            First = _first.GetRequiredService<EfScimAdmissionCoordinator<Host>>();
            Second = _second.GetRequiredService<EfScimAdmissionCoordinator<Host>>();
        }

        internal EfScimAdmissionCoordinator<Host> First { get; }

        internal EfScimAdmissionCoordinator<Host> Second { get; }

        public async ValueTask DisposeAsync()
        {
            await _second.DisposeAsync();
            await _first.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<TwoProviders> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken
        )
        {
            var providers = new TwoProviders(await server.CreateAsync(databaseLevel, efLevel, cancellationToken));
            await using (var setup = providers._first.CreateAsyncScope())
            {
                await setup
                    .ServiceProvider
                    .GetRequiredService<Host>()
                    .GetService<IRelationalDatabaseCreator>()
                    .CreateTablesAsync(cancellationToken);
            }

            await providers.First.ConfigureAsync(new ScimAdmissionOptions { Capacity = 2 }, cancellationToken);

            return providers;
        }

        /// <summary>
        /// Lets twelve entries race, alternating between both providers, and returns the admitted leases.
        /// </summary>
        internal async Task<IScimAdmissionLease[]> RaceAsync(
            CancellationToken cancellationToken
        )
        {
            var race = Enumerable
                .Range(0, 12)
                .Select(i => (i % 2 == 0
                        ? First
                        : Second)
                    .TryEnterAsync(ScimAdmissionUse.Request, cancellationToken)
                    .AsTask())
                .ToArray();

            return (await Task.WhenAll(race))
                .OfType<IScimAdmissionLease>()

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
