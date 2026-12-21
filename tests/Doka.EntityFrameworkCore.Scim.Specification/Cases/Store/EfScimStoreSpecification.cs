namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected EfScimStoreSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static DbConnection Open(
        ScimTestDatabase database
    )
    {
        var connection = database.CreateScimConnection();
        connection.Open();

        return connection;
    }

    private static HostContext Create(
        ScimTestDatabase database,
        DbConnection connection
    )
    {
        var db = Context(database, connection);
        db.Database.EnsureCreated();

        return db;
    }

    private static HostContext Context(
        ScimTestDatabase database,
        DbConnection connection
    ) => new(
        HostBuilder<HostContext>(database, connection)
            .UseScimStore("MyApp_")
            .Options);

    private static EfScimStore<HostContext> CreateStore(
        HostContext context,
        params IScimCreateMapping<HostContext>[] mappings
    ) => new(context, new ScimUserNamePreparation(), TimeProvider.System, mappings);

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

    /// <summary>A store on its own database and connection, with the host schema created.</summary>
    private sealed class HostRig : IAsyncDisposable
    {
        private readonly DbConnection _connection;

        private HostRig(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            Database = database;
            _connection = connection;
            Db = Create(database, connection);
            Store = CreateStore(Db);
        }

        internal ScimTestDatabase Database { get; }

        internal DbConnection Connection => _connection;

        internal HostContext Db { get; }

        internal EfScimStore<HostContext> Store { get; }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await Database.DisposeAsync();
        }

        internal static async Task<HostRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            return new HostRig(database, Open(database));
        }
    }

    // WHY: A callback of a case holds this instead of the database variable that the case disposes.
    private sealed class CaseContexts
    {
        private readonly ScimTestDatabase _database;

        internal CaseContexts(
            ScimTestDatabase database
        )
        {
            _database = database;
        }

        internal DbConnection Connect() => _database.CreateScimConnection();

        internal HostContext Open(
            DbConnection connection
        ) => Context(_database, connection);
    }

    private sealed class SerializationFailure : DbException
    {
        public override string SqlState => "40001";
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }

        public DbSet<LocalUser> Users => Set<LocalUser>();
    }

    private sealed class LocalUser
    {
        public int Id { get; init; }
        public required string Name { get; init; }
    }

    private sealed class Mapping : IScimCreateMapping<HostContext>
    {
        private readonly Func<HostContext, ScimProvisioningScope, ScimStoredResource, CancellationToken, Task> _stage;

        public Mapping(
            Func<HostContext, ScimProvisioningScope, ScimStoredResource, CancellationToken, Task> stage
        )
        {
            _stage = stage;
        }

        public Task StageAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimStoredResource resource,
            CancellationToken cancellationToken
        ) => _stage(context, scope, resource, cancellationToken);
    }
}
