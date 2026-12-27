namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimUniquePolicySpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimResourceTypeDefinition Asset(
        ScimUniqueness mode
    ) => new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            ScimUniquePolicyValues.Schema,
            "Asset",
            [new ScimAttributeDefinition("code", ScimAttributeType.Text, uniqueness: mode)]));

    private static ScimResourceInput Data(
        ScimResourceTypeDefinition type,
        string code
    ) => ScimResourceInputValidator.Parse(
        Encoding.UTF8.GetBytes($$"""{"schemas":["urn:example:Asset"],"code":"{{code}}"}"""),
        type);

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");

    private static EfScimStore<Host> CreateStore(
        Host context
    ) => new(context, new ScimUserNamePreparation(), TimeProvider.System, []);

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

    /// <summary>The database of one case with an open host context and its store.</summary>
    private sealed class UniqueStore : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;

        private UniqueStore(
            ScimTestDatabase database,
            DbConnection connection,
            string? prefix,
            IInterceptor? interceptor
        )
        {
            _database = database;
            _connection = connection;
            var builder = HostBuilder<Host>(database, connection);
            var store = prefix is null
                ? builder.UseScimStore()
                : builder.UseScimStore(prefix);

            Options = (interceptor is null
                ? store
                : store.AddInterceptors(interceptor)).Options;

            Db = new Host(Options);
            Store = Open(Db);
        }

        internal DbContextOptions<Host> Options { get; }

        internal Host Db { get; }

        internal EfScimStore<Host> Store { get; }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<UniqueStore> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            string? prefix = null,
            IInterceptor? interceptor = null
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var store = new UniqueStore(database, connection, prefix, interceptor);
            await store.Db.Database.EnsureCreatedAsync(TestCancellationToken);

            return store;
        }

        private static EfScimStore<Host> Open(
            Host db
        ) => CreateStore(db);

        /// <summary>Opens a second host context on a connection of its own.</summary>
        internal async Task<(Host Db, DbConnection Connection)> OpenSeparateAsync(
            IInterceptor interceptor
        )
        {
            var connection = _database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var options = HostBuilder<Host>(_database, connection)
                .UseScimStore()
                .AddInterceptors(interceptor)
                .Options;

            return (new Host(options), connection);
        }

        internal string Quote(
            string identifier
        ) => _database.QuoteIdentifier(identifier);

        internal Task<int> CountClaimsAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimAttributeClaim>()
            .CountAsync(cancellationToken);

        internal Task<int> CountPoliciesAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimUniquePolicy>()
            .CountAsync(cancellationToken);

        internal Task<int> CountJournalAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
