using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUnboundGenerationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimUnboundGenerationSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static DbContextOptions<Db> LinkOptions(
        ScimTestDatabase database
    )
    {
        var settings = new DbContextOptionsBuilder<Db>();
        database.UseHost(settings);

        return settings.UseScimStore("Links_")
            .Options;
    }

    private static EfScimStore<Db> MappedStore(
        Db db,
        params ScimAccountMapping<Db>[] maps
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, [], maps, maps);

    private sealed class Db : DbContext
    {
        public Db(
            DbContextOptions<Db> options
        ) : base(options) { }
    }

    private sealed class Unmatched : IScimAccountHost<Db>
    {
        private int _resolutions;
        internal int Resolutions => Volatile.Read(ref _resolutions);

        public Task<ScimAccountIdentity?> ResolveAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _resolutions);
            return Task.FromResult<ScimAccountIdentity?>(null);
        }

        public Task<ScimLocalAccount> ReadAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => Task.FromResult(new ScimLocalAccount(true, false));

        public Task AuthorizeAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task ApplyAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;
    }
}
