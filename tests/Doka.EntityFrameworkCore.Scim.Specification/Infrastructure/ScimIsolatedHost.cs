namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Host options whose SCIM store services live in an internal service provider of their own, plus a second provider
/// for contexts that share the connection of the host; it reproduces a host that keeps its store services apart.
/// </summary>
internal sealed class ScimIsolatedHost : IAsyncDisposable
{
    private readonly ScimTestDatabase _database;
    private readonly ServiceProvider _hostRoot;
    private readonly ServiceProvider _targetRoot;

    internal ScimIsolatedHost(
        ScimTestDatabase database
    )
    {
        _database = database;
        var hostOptions = new DbContextOptionsBuilder();
        ConfigureEngine(hostOptions);
        var hostServices = new ServiceCollection().AddScimStoreServicesFromOptions(hostOptions.Options);
        var targetServices = new ServiceCollection().AddConfiguredProvider(hostOptions.Options);
        _hostRoot = hostServices.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _targetRoot = targetServices.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public async ValueTask DisposeAsync()
    {
        await _targetRoot.DisposeAsync();
        await _hostRoot.DisposeAsync();
    }

    /// <summary>Configures a host context on the isolated store services.</summary>
    internal void Configure(
        DbContextOptionsBuilder builder
    )
    {
        ConfigureEngine(builder);
        builder.UseInternalServiceProvider(_hostRoot);
    }

    /// <summary>Configures a context that shares the connection of the host.</summary>
    internal void ConfigureShared(
        DbConnection shared,
        DbContextOptionsBuilder builder
    )
    {
        _database.UseHost(builder, shared);
        builder.UseInternalServiceProvider(_targetRoot);
    }

    private void ConfigureEngine(
        DbContextOptionsBuilder builder
    )
    {
        _database.UseHost(builder);
        builder.UseScimStore();
    }
}
