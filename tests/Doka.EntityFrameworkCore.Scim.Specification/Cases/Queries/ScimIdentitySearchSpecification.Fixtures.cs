using System.Diagnostics.Metrics;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimIdentitySearchSpecification<TServer>
{
    /// <summary>
    /// An empty user search whose duration measurements are captured while the activity of the case is current.
    /// </summary>
    private sealed class MeasuredSearch : IAsyncDisposable
    {
        private readonly Activity _activity = new("search-measurement-test");
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly ScimSearchContext _db;
        private readonly MeterListener _listener = new();
        private readonly EfScimIdentitySearch<ScimSearchContext> _search;

        private MeasuredSearch(
            ScimTestDatabase database,
            DbConnection connection,
            Action<DbContextOptionsBuilder<ScimSearchContext>>? configure
        )
        {
            _database = database;
            _connection = connection;
            var builder = HostBuilder<ScimSearchContext>(database, connection)
                .UseScimStore("Metrics_");

            configure?.Invoke(builder);
            _db = new ScimSearchContext(builder.Options);
            _search = new EfScimIdentitySearch<ScimSearchContext>(_db, new ScimUserNamePreparation());
            _listener.InstrumentPublished = (instrument, observer) =>
            {
                if (instrument.Meter.Name == "Doka.EntityFrameworkCore.Scim"
                    && instrument.Name == "doka.scim.search.duration")
                {
                    observer.EnableMeasurementEvents(instrument);
                }
            };

            _listener.SetMeasurementEventCallback<double>((_, duration, tags, _) =>
            {
                if (Activity.Current == _activity)
                {
                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    Captures.Add(new Measurement(duration, tags.ToArray()));
                }
            });
        }

        internal List<Measurement> Captures { get; } = [];

        internal ScimIdentitySearchRequest Request { get; } = new(
            new ScimProvisioningScope("tenant", "source", "actor"),
            ScimIdentityResourceTypes.User,
            null,
            null,
            false,
            1,
            1,
            true,
            null,
            (_, _) => true,
            null);

        public async ValueTask DisposeAsync()
        {
            _listener.Dispose();
            _activity.Dispose();
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        /// <summary>Runs one collection search inside the activity that marks this case's measurements.</summary>
        internal Task<ScimIdentityPage> SearchAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        ) => MeasureAsync(() => _search.SearchAsync(request, cancellationToken));

        /// <summary>Runs one root search inside the activity that marks this case's measurements.</summary>
        internal Task<ScimIdentityPage> SearchAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => MeasureAsync(() => _search.SearchAsync(requests, cancellationToken));

        // WHY: Activity.Current is an async local, so a start inside the asynchronous factory would not reach the
        // case; the measured search starts the activity in its own flow.
        private async Task<ScimIdentityPage> MeasureAsync(
            Func<Task<ScimIdentityPage>> search
        )
        {
            _activity.Start();
            try
            {
                return await search();
            }
            finally
            {
                _activity.Stop();
            }
        }

        internal static async Task<MeasuredSearch> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken,
            Action<DbContextOptionsBuilder<ScimSearchContext>>? configure = null
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(cancellationToken);
            var measured = new MeasuredSearch(database, connection, configure);
            await measured._db.Database.EnsureCreatedAsync(cancellationToken);
            measured._listener.Start();

            return measured;
        }
    }

    /// <summary>One duration measurement and its tags.</summary>
    private sealed record Measurement(
        double Duration,
        KeyValuePair<string, object?>[] Tags
    );

    /// <summary>
    /// A user with a public login, a private display name and a private cost center, searched by an inventory that
    /// may read neither the display name nor the enterprise extension.
    /// </summary>
    private sealed class DirectSearch : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly ScimSearchContext _db;
        private string _id = string.Empty;

        private DirectSearch(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            _db = new ScimSearchContext(
                HostBuilder<ScimSearchContext>(database, connection)
                    .UseScimStore("Scope_")
                    .Options);

            Search = new EfScimIdentitySearch<ScimSearchContext>(_db, new ScimUserNamePreparation());
        }

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<DirectSearch> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(cancellationToken);
            var direct = new DirectSearch(database, connection);
            await direct._db.Database.EnsureCreatedAsync(cancellationToken);
            await direct.CreateUserAsync(cancellationToken);

            return direct;
        }

        /// <summary>
        /// Builds the search of the operation: plain rows or a root search with a field variant for the user, or a
        /// filter, sort, count or schema filter on an unreadable field, or a search that may not read the id.
        /// </summary>
        internal ScimIdentitySearchRequest Request(
            string operation
        )
        {
            var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
            var restricted = new ScimProvisioningScope("tenant", "source", "admin")
                .WithSchemaReadPolicy(schema => schema != enterprise)
                .WithReadPolicy((_, field) => field != "displayName"
                    && (operation != "missing-identity" || field != "id"));

            var filter = operation switch
            {
                "filter" or "count" => Filter("displayName eq \"private-name\""),
                "schema-filter" => Filter(enterprise + ":costCenter pr"),
                _ => null,
            };

            return new ScimIdentitySearchRequest(
                restricted,
                ScimIdentityResourceTypes.User,
                filter,
                operation == "sort"
                    ? "displayName"
                    : "userName",
                false,
                1,
                operation == "count"
                    ? 0
                    : 1,
                true,
                null,
                (_, _) => true,
                null,
                CanReadSchema: _ => true,
                FieldVariants: operation is "rows" or "root"
                    ?
                    [
                        new ScimSearchFieldVariant(
                            new HashSet<string>(StringComparer.Ordinal) { _id },
                            _ => true,
                            (_, _) => true,
                            new string('b', 64)),
                    ]
                    : null);
        }

        private static ScimFilter Filter(
            string expression
        ) => ScimFilterParser.TryParse(expression, out var filter, out _)
            ? filter
            : throw new InvalidOperationException("The filter does not parse.");

        private async Task CreateUserAsync(
            CancellationToken cancellationToken
        )
        {
            var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
            var body = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["schemas"] = new[] { ScimIdentitySchemas.User.Id, enterprise },
                ["userName"] = "public-login",
                ["displayName"] = "private-name",
                [enterprise] = new { costCenter = "private-cost" },
            };

            var store = new EfScimStore<ScimSearchContext>(_db, new ScimUserNamePreparation(), TimeProvider.System, []);
            var user = await store.CreateAsync(
                new ScimProvisioningScope("tenant", "source", "admin"),
                ScimIdentityResourceTypes.User,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(body),
                    ScimIdentityResourceTypes.User),
                cancellationToken);

            _id = user
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The user has no id.");
        }
    }
}
