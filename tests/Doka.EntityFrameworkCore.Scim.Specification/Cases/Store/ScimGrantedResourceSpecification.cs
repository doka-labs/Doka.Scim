namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimGrantedResourceSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimGrantedResourceSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimResourceTypeDefinition UserType => ScimIdentityResourceTypes.User;

    private static string EnterpriseSchema => UserType.Extensions.Single()
        .Schema.Id;

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");

    private static DbContextOptionsBuilder<TContext> HostBuilder<TContext>(
        ScimTestDatabase database,
        DbConnection connection
    )
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.UseHost(builder, connection);

        return builder;
    }

    /// <summary>The database of one case with an open host context that carries the SCIM store model.</summary>
    private sealed class GrantedStore : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;

        private GrantedStore(
            ScimTestDatabase database,
            DbConnection connection,
            IScimResourceMapping<Host>[] mappings
        )
        {
            _database = database;
            _connection = connection;
            Db = new Host(
                HostBuilder<Host>(database, connection)
                    .UseScimStore()
                    .Options);

            Store = new EfScimStore<Host>(Db, Names, TimeProvider.System, [], mappings);
        }

        internal Host Db { get; }

        internal ScimUserNamePreparation Names { get; } = new();

        internal EfScimStore<Host> Store { get; }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<GrantedStore> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken,
            params IScimResourceMapping<Host>[] mappings
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(cancellationToken);
            var store = new GrantedStore(database, connection, mappings);
            await store.Db.Database.EnsureCreatedAsync(cancellationToken);

            return store;
        }

        /// <summary>Selects the stored attribute rows of one enterprise manager path.</summary>
        internal IQueryable<ScimAttributeRecord> ManagerRows(
            string path
        ) => Db
            .Set<ScimAttributeRecord>()
            .Where(row => row.SchemaId == EnterpriseSchema && row.AttributePath == path);
    }

    /// <summary>Records the user name of every resource a mapping stages.</summary>
    private sealed class Observer : IScimResourceMapping<Host>
    {
        internal List<string> Names { get; } = [];

        public Task StageAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            var snapshot = after ?? before ?? throw new InvalidOperationException("The mapping staged nothing.");
            Names.Add(
                snapshot
                    .Resource
                    .GetProperty("userName")
                    .GetString()
                ?? throw new InvalidOperationException("The staged resource has no user name."));

            return Task.CompletedTask;
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
