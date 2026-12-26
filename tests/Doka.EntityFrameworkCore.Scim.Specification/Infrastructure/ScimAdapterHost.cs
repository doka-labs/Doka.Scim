using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A host context with its own inventory on one test database, configured the way an application registers the
/// adapter; the tables exist once <see cref="StartAsync(ScimTestDatabase, CancellationToken)" /> returns.
/// </summary>
internal sealed class ScimAdapterHost : IAsyncDisposable
{
    /// <summary>The table prefix of the host inventory.</summary>
    private const string Prefix = "Org_";

    private readonly ScimTestDatabase _database;
    private readonly ServiceProvider _efRoot;

    private ScimAdapterHost(
        ScimTestDatabase database,
        ServiceProvider efRoot,
        DbContextOptions adapterOptions,
        ScimMaterializationCounter returnedFields,
        ServiceProvider provider
    )
    {
        _database = database;
        _efRoot = efRoot;
        AdapterOptions = adapterOptions;
        ReturnedFields = returnedFields;
        Provider = provider;
    }

    /// <summary>Gets the adapter options on the internal service provider of the host.</summary>
    internal DbContextOptions AdapterOptions { get; }

    /// <summary>Gets the counter of the extension rows every context of the host materializes.</summary>
    internal ScimMaterializationCounter ReturnedFields { get; }

    /// <summary>Gets the application services with the host context and the resource store.</summary>
    internal ServiceProvider Provider { get; }

    /// <summary>Gets the name of the Entity Framework provider of the engine.</summary>
    internal string ProviderName => _database.ProviderName;

    public async ValueTask DisposeAsync()
    {
        await Provider.DisposeAsync();
        await _efRoot.DisposeAsync();
    }

    /// <summary>Starts a host.</summary>
    internal static Task<ScimAdapterHost> StartAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    ) => StartAsync(database, _ => { }, _ => { }, cancellationToken);

    /// <summary>
    ///     Starts a host whose Entity Framework services, host context options and application services a test extends;
    ///     without the creation of the tables it is the restart of a host on the same database.
    /// </summary>
    internal static async Task<ScimAdapterHost> StartAsync(
        ScimTestDatabase database,
        Action<IServiceCollection> extendEf,
        Action<DbContextOptionsBuilder> extendHost,
        CancellationToken cancellationToken,
        Action<IServiceCollection>? extendServices = null,
        bool createTables = true
    )
    {
        var adapterOptions = new DbContextOptionsBuilder();
        database.UseScim(adapterOptions, Prefix);
        var efServices = new ServiceCollection();
        var returnedFields = new ScimMaterializationCounter();
        efServices.AddSingleton<ISingletonInterceptor>(returnedFields);
        efServices.AddScimStoreServicesFromOptions(adapterOptions.Options);
        extendEf(efServices);
        var efRoot = efServices.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        adapterOptions.UseInternalServiceProvider(efRoot);
        var services = new ServiceCollection();
        services.AddDbContext<ScimAdapterContext>(builder =>
        {
            database.UseScim(builder, Prefix);
            builder.UseInternalServiceProvider(efRoot);
            extendHost(builder);
        });

        services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
        services.AddScimResourceStore<ScimAdapterContext>();
        ScimHostAllocation.Configure(services);
        extendServices?.Invoke(services);
        var host = new ScimAdapterHost(
            database,
            efRoot,
            adapterOptions.Options,
            returnedFields,
            services.BuildServiceProvider());

        if (!createTables)
        {
            return host;
        }

        await using var creation = host.Provider.CreateAsyncScope();
        await creation
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        return host;
    }

    /// <summary>Configures a further context on the same database and internal service provider.</summary>
    internal void ConfigureFixture(
        DbContextOptionsBuilder builder
    )
    {
        _database.UseScim(builder, Prefix);
        builder.UseInternalServiceProvider(_efRoot);
    }

    /// <summary>Creates options of a further context type on the same database and internal service provider.</summary>
    internal DbContextOptionsBuilder<TContext> CreateOptions<TContext>()
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>();
        ConfigureFixture(options);

        return options;
    }

    /// <summary>Creates a search context on the same database whose reader commands the observer records.</summary>
    internal ScimSearchContext CreateSearchContext(
        ScimQueryObserver observer
    ) => new(
        CreateOptions<ScimSearchContext>()
            .AddInterceptors(observer)
            .Options);

    /// <summary>Opens an application scope.</summary>
    internal AsyncServiceScope CreateScope() => Provider.CreateAsyncScope();
}
