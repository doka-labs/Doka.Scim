namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimJournalSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimResourceTypeDefinition UserType => ScimIdentityResourceTypes.User;

    private static DbContextOptionsBuilder<TContext> HostBuilder<TContext>(
        ScimTestDatabase database
    )
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.UseHost(builder);

        return builder;
    }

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

    /// <summary>
    /// A journal store on its own database and connection, on a clock that the case advances, optionally with a
    /// query observer.
    /// </summary>
    private sealed class JournalRig : IAsyncDisposable
    {
        private readonly DbConnection _connection;

        private JournalRig(
            ScimTestDatabase database,
            DbConnection connection,
            ScimQueryObserver? observer
        )
        {
            Database = database;
            _connection = connection;
            Observer = observer ?? new ScimQueryObserver();
            var builder = HostBuilder<DbContext>(database, connection)
                .UseScimStore();

            Options = (observer is null
                ? builder
                : builder.AddInterceptors(observer)).Options;

            Db = new DbContext(Options);
        }

        internal ScimTestDatabase Database { get; }

        internal ScimQueryObserver Observer { get; }

        internal DbContextOptions Options { get; }

        internal DbContext Db { get; }

        internal Clock Clock { get; } = new();

        internal List<IAsyncDisposable> Disposables { get; } = [];

        public async ValueTask DisposeAsync()
        {
            foreach (var disposable in Disposables)
            {
                await disposable.DisposeAsync();
            }

            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await Database.DisposeAsync();
        }

        internal static async Task<JournalRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool observed = false
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var rig = new JournalRig(
                database,
                connection,
                observed
                    ? new ScimQueryObserver()
                    : null);

            await rig.Db.Database.EnsureCreatedAsync(TestCancellationToken);

            return rig;
        }

        internal EfScimStore<DbContext> Store(
            ScimJournalPolicy? policy = null,
            IScimResourceMapping<DbContext>[]? mappings = null
        ) => new(Db, new ScimUserNamePreparation(), Clock, [], mappings ?? [], journalPolicy: policy);

        internal EfScimJournal<DbContext> Journal(
            EfScimStore<DbContext> store,
            ScimJournalPolicy policy
        ) => new(Db, store, policy, Clock);
    }

    private sealed class PayloadPolicy : ScimJournalPolicy
    {
        private readonly bool _mappings;
        private readonly bool _values;

        public PayloadPolicy(
            bool values,
            bool mappings
        )
        {
            _values = values;
            _mappings = mappings;
        }

        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => true;

        public override bool ReadPath(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => path == "userName";

        public override bool ReadValue(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => _values;

        public override bool ReadMappings(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId
        ) => _mappings;
    }

    private sealed class GrantUntilRead : ScimJournalPolicy
    {
        private readonly ScimQueryObserver _observer;

        public GrantUntilRead(
            ScimQueryObserver observer
        )
        {
            _observer = observer;
        }

        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => _observer.Reads.Count == 0;
    }

    private sealed class ExtensionAuditPolicy : ScimJournalPolicy
    {
        private readonly string _schema;

        public ExtensionAuditPolicy(
            string schema
        )
        {
            _schema = schema;
        }

        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => true;

        public override bool ReadPath(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => true;

        public override bool ReadValue(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => true;

        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => schemaId == _schema && path == "id";
    }

    private sealed class BeforeBegin : DbTransactionInterceptor
    {
        private readonly Func<CancellationToken, Task> _extend;

        public BeforeBegin(
            Func<CancellationToken, Task> extend
        )
        {
            _extend = extend;
        }

        internal bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Fired)
            {
                Fired = true;
                await _extend(cancellationToken);
            }

            return result;
        }
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _time = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _time;

        internal void Advance(
            TimeSpan by
        ) => _time = _time.Add(by);
    }

    private sealed class AuditPolicy : ScimJournalPolicy
    {
        internal bool Revoked { get; set; }
        internal bool RevealMappings { get; set; }

        public override bool ReadMappings(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId
        ) => RevealMappings;

        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => !Revoked && scope.ActorId == "auditor";

        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => path is "name.givenName" or "password";

        public override bool ReadPath(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => path == "name.givenName";

        public override bool ReadValue(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId,
            string path
        ) => true;
    }
}
