using System.Transactions;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBulkIsolationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CanExecuteScopedPairAsync_ThreeCleanWriters_ProvesIndependenceOnlyOnEnginesThatQueueWriters(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);

        // Act
        var independent = await bench.ProveAsync(bench.Original, bench.First, bench.Second, cancellationToken);

        // Assert
        Assert.Equal(QueuesInventoryWriters(database), independent);
    }

    [Theory]
    [DatabaseLines("original")]
    [DatabaseLines("first")]
    [DatabaseLines("second")]
    public async Task CanExecuteScopedPairAsync_WriterInsideAnOpenHostTransaction_DisprovesIndependence(
        int databaseLevel,
        int efLevel,
        string role
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);
        await bench
            .Role(role)
            .ServiceProvider
            .GetRequiredService<Store>()
            .Database
            .BeginTransactionAsync(cancellationToken);

        // Act
        var independent = await bench.ProveAsync(bench.Original, bench.First, bench.Second, cancellationToken);

        // Assert
        Assert.False(independent);
    }

    [Theory]
    [DatabaseLines("original")]
    [DatabaseLines("first")]
    [DatabaseLines("second")]
    public async Task CanExecuteScopedPairAsync_WriterTrackingHostRows_DisprovesIndependence(
        int databaseLevel,
        int efLevel,
        string role
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);
        await bench
            .Role(role)
            .ServiceProvider
            .GetRequiredService<Store>()
            .Set<ScimResourceRecord>()
            .LoadAsync(cancellationToken);

        // Act
        var independent = await bench.ProveAsync(bench.Original, bench.First, bench.Second, cancellationToken);

        // Assert
        Assert.False(independent);
    }

    [Theory]
    [DatabaseLines]
    public async Task CanExecuteScopedPairAsync_InsideAnAmbientTransaction_DisprovesIndependence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);
        using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);

        // Act
        var independent = await bench.ProveAsync(bench.Original, bench.First, bench.Second, cancellationToken);

        // Assert
        Assert.False(independent);
    }

    [Theory]
    [DatabaseLines("original", "original", "second")]
    [DatabaseLines("original", "first", "original")]
    [DatabaseLines("original", "first", "first")]
    public async Task CanExecuteScopedPairAsync_OneWriterInTwoRoles_DisprovesIndependence(
        int databaseLevel,
        int efLevel,
        string proof,
        string first,
        string second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);

        // Act
        var independent = await bench.ProveAsync(
            bench.Role(proof),
            bench.Role(first),
            bench.Role(second),
            cancellationToken);

        // Assert
        Assert.False(independent);
    }

    [Theory]
    [DatabaseLines]
    public async Task CanExecuteScopedPairAsync_WritersSharingOneConnection_DisprovesIndependence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var bench = await Bench.StartAsync(database, connection, cancellationToken);

        // Act
        var independent = await bench.ProveAsync(bench.Original, bench.First, bench.Second, cancellationToken);

        // Assert
        Assert.False(independent);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CanExecuteScopedPairAsync_WriterOnAnotherDatabase_DisprovesIndependence(
        int databaseLevel,
        int efLevel,
        bool foreignSecond
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var elsewhere = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);
        await using var foreign = await Bench.StartAsync(elsewhere, null, cancellationToken);
        var (first, second) = foreignSecond
            ? (bench.First, foreign.Second)
            : (foreign.First, bench.Second);

        // Act
        var independent = await bench.ProveAsync(bench.Original, first, second, cancellationToken);

        // Assert
        Assert.False(independent);
    }

    private sealed class Bench : IAsyncDisposable
    {
        private readonly string[] _ids;
        private readonly ServiceProvider _provider;

        private Bench(
            ServiceProvider provider,
            string[] ids
        )
        {
            _provider = provider;
            _ids = ids;
            Original = provider.CreateAsyncScope();
            First = provider.CreateAsyncScope();
            Second = provider.CreateAsyncScope();
        }

        internal AsyncServiceScope Original { get; }
        internal AsyncServiceScope First { get; }
        internal AsyncServiceScope Second { get; }

        public async ValueTask DisposeAsync()
        {
            await Second.DisposeAsync();
            await First.DisposeAsync();
            await Original.DisposeAsync();
            await _provider.DisposeAsync();
        }

        internal static async Task<Bench> StartAsync(
            ScimTestDatabase database,
            DbConnection? shared,
            CancellationToken cancellationToken,
            params IInterceptor[] interceptors
        )
        {
            // WHY: The option callbacks below are kept by the service registrations; they bind the methods of the
            // database instead of capturing the variable that the case disposes.
            Func<DbContextOptionsBuilder, DbContextOptionsBuilder> useHost = database.UseHost;
            Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useConnection = database.UseHost;
            var services = new ServiceCollection();
            services.AddDbContext<Store>(options => (shared is null
                    ? useHost(options)
                    : useConnection(options, shared))
                .UseScimStore("Pair_")
                .AddInterceptors(interceptors));

            services.AddScimResourceStore<Store>();
            var provider = services.BuildServiceProvider();
            try
            {
                var ids = new string[2];
                await using var setup = provider.CreateAsyncScope();
                await setup
                    .ServiceProvider
                    .GetRequiredService<Store>()
                    .GetService<IRelationalDatabaseCreator>()
                    .CreateTablesAsync(cancellationToken);

                var store = setup.ServiceProvider.GetRequiredService<IScimResourceStore>();
                for (var index = 0; index < ids.Length; index++)
                {
                    ids[index] = (await store.CreateUserAsync(
                        PairScope,
                        new ScimUserCreate("person" + index),
                        cancellationToken)).Id;
                }

                return new Bench(provider, ids);
            }
            catch
            {
                await provider.DisposeAsync();
                throw;
            }
        }

        /// <summary>Gets the scope that plays the named role: original, first or second.</summary>
        internal AsyncServiceScope Role(
            string role
        ) => role switch
        {
            "original" => Original,
            "first" => First,
            "second" => Second,
            _ => throw new ArgumentOutOfRangeException(nameof(role)),
        };

        internal Task<bool> ProveAsync(
            AsyncServiceScope original,
            AsyncServiceScope first,
            AsyncServiceScope second,
            CancellationToken cancellationToken
        ) => ProveAsync(original, Writer(first), Writer(second), cancellationToken);

        internal Task<bool> ProveAsync(
            AsyncServiceScope original,
            IScimBulkResourceIsolation first,
            IScimBulkResourceIsolation second,
            CancellationToken cancellationToken
        )
        {
            IScimBulkResourceIsolation proof = Writer(original);

            return proof.CanExecuteScopedPairAsync(
                PairScope.TenantId,
                PairScope.SourceId,
                DisplayNameCommand(_ids[0]),
                first,
                DisplayNameCommand(_ids[1]),
                second,
                cancellationToken);
        }

        /// <summary>Renames the user of the given index through the writer of the given scope.</summary>
        internal Task<ScimResourceSnapshot> RenameAsync(
            AsyncServiceScope writer,
            int index,
            CancellationToken cancellationToken
        )
        {
            var command = DisplayNameCommand(_ids[index]);

            return Writer(writer)
                .PatchAsync(
                    PairScope,
                    command.ResourceType,
                    _ids[index],
                    ScimPatchParser.ParseElement(Assert.NotNull(command.Data), command.ResourceType),
                    null,
                    cancellationToken);
        }

        internal static EfScimStore<Store> Writer(
            AsyncServiceScope scope
        ) => scope.ServiceProvider.GetRequiredService<EfScimStore<Store>>();
    }
}
