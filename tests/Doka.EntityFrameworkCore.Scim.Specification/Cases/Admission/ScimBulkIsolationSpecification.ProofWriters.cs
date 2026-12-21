using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBulkIsolationSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CanExecuteScopedPairAsync_WriterOfAnotherContextType_DisprovesIndependence(
        int databaseLevel,
        int efLevel,
        bool foreignSecond
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);
        await using var twins = BuildWriters<Twin>(database, "Pair_");
        await using var scope = twins.CreateAsyncScope();
        var twin = scope.ServiceProvider.GetRequiredService<EfScimStore<Twin>>();
        var (first, second) = Pair(bench, twin, foreignSecond);

        // Act
        var independent = await bench.ProveAsync(bench.Original, first, second, cancellationToken);

        // Assert
        Assert.False(independent);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CanExecuteScopedPairAsync_WriterWithAnotherModelOfTheSameDatabase_DisprovesIndependence(
        int databaseLevel,
        int efLevel,
        bool foreignSecond
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var bench = await Bench.StartAsync(database, null, cancellationToken);
        await using var others = BuildWriters<Store>(database, "Other_");
        await using var scope = others.CreateAsyncScope();
        var other = scope.ServiceProvider.GetRequiredService<EfScimStore<Store>>();
        var (first, second) = Pair(bench, other, foreignSecond);

        // Act
        var independent = await bench.ProveAsync(bench.Original, first, second, cancellationToken);

        // Assert
        Assert.False(independent);
    }

    /// <summary>Puts the foreign writer into the second or the first role next to a writer of the bench.</summary>
    private static (IScimBulkResourceIsolation First, IScimBulkResourceIsolation Second) Pair(
        Bench bench,
        IScimBulkResourceIsolation foreign,
        bool foreignSecond
    ) => foreignSecond
        ? (Bench.Writer(bench.First), foreign)
        : (foreign, Bench.Writer(bench.Second));

    private static ServiceProvider BuildWriters<TContext>(
        ScimTestDatabase database,
        string tablePrefix
    )
        where TContext : DbContext
    {
        // WHY: The option callback below is kept by the service registration; it binds the method of the database
        // instead of capturing the variable that the case disposes.
        Func<DbContextOptionsBuilder, DbContextOptionsBuilder> useHost = database.UseHost;
        var services = new ServiceCollection();
        services.AddDbContext<TContext>(options => useHost(options)
            .UseScimStore(tablePrefix));

        services.AddScimResourceStore<TContext>();

        return services.BuildServiceProvider();
    }

    // WHY: A second context type of the host on the same database and tables; its store is not the store of the
    // context the Bulk request writes through.
    private sealed class Twin : DbContext
    {
        public Twin(
            DbContextOptions<Twin> options
        ) : base(options) { }
    }
}
