using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimCustomAttributeSpecification(
        TServer server
    ) : base(server) { }

    private Task<StoreHost> CreateStoreAsync(
        int databaseLevel,
        int efLevel,
        Action<IServiceCollection> configure,
        CancellationToken cancellationToken
    ) => CreateStoreAsync(databaseLevel, efLevel, configure, [], cancellationToken);

    private async Task<StoreHost> CreateStoreAsync(
        int databaseLevel,
        int efLevel,
        Action<IServiceCollection> configure,
        IInterceptor[] interceptors,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var services = new ServiceCollection();
        services.AddDbContext<Host>(builder => database
            .UseHost(builder)
            .AddInterceptors(interceptors));

        services.AddScimResourceStore<Host>("Demo_");
        configure(services);
        var store = new StoreHost(database, services.BuildServiceProvider());
        try
        {
            await using var creation = store.Services.CreateAsyncScope();
            await creation
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }
        catch
        {
            await store.DisposeAsync();

            throw;
        }

        return store;
    }

    private static void AddProtection(
        IServiceCollection services
    ) => services.AddSingleton<IScimCustomAttributeProtection>(
        new ScimCustomAttributeProtection(new ScimRetainedKeyRing()));

    /// <summary>Owns the test database and the service provider whose options callback reads it.</summary>
    private protected sealed class StoreHost : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;

        public StoreHost(
            ScimTestDatabase database,
            ServiceProvider services
        )
        {
            _database = database;
            Services = services;
        }

        public ServiceProvider Services { get; }

        /// <summary>Gets whether the engine protects decisions with locking reads.</summary>
        public bool HasLockingReads => ScimDecisionGate.HasLockingReads(_database);

        public async ValueTask DisposeAsync()
        {
            // WHY: The options callback of the provider reads the database, so the provider ends first.
            await Services.DisposeAsync();
            await _database.DisposeAsync();
        }

        public bool IsLockFailure(
            Exception error
        ) => _database.IsLockFailure(error);
    }

    private protected sealed class Authority : IScimPrivateUniquenessAuthority
    {
        private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

        public byte[] CreateTag(
            ReadOnlySpan<byte> commitment
        ) => HMACSHA256.HashData(_key, commitment);
    }

    private protected sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
