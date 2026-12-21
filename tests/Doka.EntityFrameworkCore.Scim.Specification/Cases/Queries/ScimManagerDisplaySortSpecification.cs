namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Pages through users sorted by the display name of their manager. Only authorized manager displays order the
/// page; users whose manager is not readable or missing sort as unassigned, and the keyset applies before paging.
/// </summary>
public abstract class ScimManagerDisplaySortSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimManagerDisplaySortSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task SearchAsync_ManagerDisplaySortPagedForward_ReturnsAuthorizedManagersInOrderAndUnassignedLast(
        int databaseLevel,
        int efLevel,
        bool root,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var catalog = await ManagerCatalog.CreateAsync(database, cancellationToken);

        var expected = catalog.ExpectedOrder(root, descending);

        // Act
        var pages = await catalog.WalkForwardAsync(root, descending, expected.Length + 1, cancellationToken);

        // Assert
        Assert.Equal(
            expected,
            pages.Select(page => page.Resources.Single()
                .Id));

        Assert.All(pages, page => Assert.Equal(expected.Length, page.TotalResults));
        Assert.Null(pages[^1].Next);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task SearchAsync_ManagerDisplaySortBackwardFromTheLastPage_ReturnsTheSecondToLastResource(
        int databaseLevel,
        int efLevel,
        bool root,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var catalog = await ManagerCatalog.CreateAsync(database, cancellationToken);

        var expected = catalog.ExpectedOrder(root, descending);
        var pages = await catalog.WalkForwardAsync(root, descending, expected.Length + 1, cancellationToken);
        var previous = pages[^1].Previous
            ?? throw new InvalidOperationException("The last forward page offers no previous position.");

        // Act
        var reverse = await catalog.PageAsync(
            catalog.Request(descending) with
            {
                After = previous,
                Backward = true,
            },
            root,
            cancellationToken);

        // Assert
        Assert.Equal(
            expected[^2],
            Assert.Single(reverse.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task SearchAsync_ManagerDisplaySort_OrdersAndLimitsTheRowsInTheDatabase(
        int databaseLevel,
        int efLevel,
        bool root,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var catalog = await ManagerCatalog.CreateAsync(database, cancellationToken);

        var expected = catalog.ExpectedOrder(root, descending);
        catalog.Observer.Reads.Clear();

        // Act
        await catalog.WalkForwardAsync(root, descending, expected.Length + 1, cancellationToken);

        // Assert
        Assert.Contains(
            catalog.Observer.Reads,
            sql => sql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)
                && catalog.Database.LimitsRows(sql)
                && sql.Contains("DisplaySort", StringComparison.Ordinal));
    }

    /// <summary>
    /// Two managers with readable displays, one manager outside the readable set, their employees, one user
    /// without a manager and one group. The test owns the database; the catalog disposes its context and connection.
    /// </summary>
    private sealed class ManagerCatalog : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimSearchContext _db;
        private readonly EfScimIdentitySearch<ScimSearchContext> _lookup;
        private readonly EfScimStore<ScimSearchContext> _store;
        private string _alpha = "";
        private string _first = "";
        private string _last = "";
        private string _missing = "";
        private string _restricted = "";
        private string _team = "";
        private string _zulu = "";

        private ManagerCatalog(
            ScimTestDatabase database,
            DbConnection connection,
            ScimQueryObserver observer,
            ScimSearchContext db
        )
        {
            Database = database;
            _connection = connection;
            Observer = observer;
            _db = db;
            var names = new ScimUserNamePreparation();
            _store = new EfScimStore<ScimSearchContext>(db, names, TimeProvider.System, []);
            _lookup = new EfScimIdentitySearch<ScimSearchContext>(db, names);
        }

        internal ScimTestDatabase Database { get; }

        internal ScimQueryObserver Observer { get; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<ManagerCatalog> CreateAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(cancellationToken);
            var observer = new ScimQueryObserver();
            var builder = new DbContextOptionsBuilder<ScimSearchContext>();
            database
                .UseHost(builder, connection)
                .UseScimStore("Managers_")
                .AddInterceptors(observer);

            var db = new ScimSearchContext(builder.Options);
            var catalog = new ManagerCatalog(database, connection, observer, db);
            await db.Database.EnsureCreatedAsync(cancellationToken);
            await catalog.SeedAsync(cancellationToken);

            return catalog;
        }

        /// <summary>The expected order: managed users by manager display, then the unassigned ones by id.</summary>
        internal string[] ExpectedOrder(
            bool root,
            bool descending
        )
        {
            string[] unassigned = root
                ? [_restricted, _missing, _team]
                : [_restricted, _missing];

            var empty = unassigned
                .Order(StringComparer.Ordinal)
                .ToArray();

            return descending
                ? [.. empty, _last, _first]
                : [_first, _last, .. empty];
        }

        internal ScimIdentitySearchRequest Request(
            bool descending
        ) => new(
            ScimManagerDisplaySortValues.ManagerCatalog.Scope,
            ScimIdentityResourceTypes.User,
            null,
            ScimManagerDisplaySortValues.ManagerCatalog.Enterprise + ":manager.displayName",
            descending,
            1,
            1,
            true,
            null,
            (_, _) => true,
            [_first, _last, _restricted, _missing],
            CanReadSchema: _ => true)
        {
            ManagerDisplayTargets = new ScimManagerDisplayTargets([_alpha, _zulu]),
        };

        internal Task<ScimIdentityPage> PageAsync(
            ScimIdentitySearchRequest page,
            bool root,
            CancellationToken cancellationToken
        ) => root
            ? _lookup.SearchAsync(
                [
                    page, page with
                    {
                        ResourceType = ScimIdentityResourceTypes.Group,
                        AllowedIds = [_team],
                    },
                ],
                cancellationToken)
            : _lookup.SearchAsync(page, cancellationToken);

        /// <summary>
        /// Follows the next position from the first page until none is left or the page budget is spent.
        /// </summary>
        internal async Task<ScimIdentityPage[]> WalkForwardAsync(
            bool root,
            bool descending,
            int pageBudget,
            CancellationToken cancellationToken
        )
        {
            var request = Request(descending);
            var pages = new List<ScimIdentityPage> { await PageAsync(request, root, cancellationToken) };
            while (pages[^1].Next is { } next
                && pages.Count < pageBudget)
            {
                pages.Add(await PageAsync(request with { After = next }, root, cancellationToken));
            }

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            return pages.ToArray();
        }

        private async Task SeedAsync(
            CancellationToken cancellationToken
        )
        {
            _alpha = await UserAsync("lead-a", "Alpha", null, cancellationToken);
            _zulu = await UserAsync("lead-z", "Zulu", null, cancellationToken);
            var hidden = await UserAsync("lead-hidden", "Aaron", null, cancellationToken);
            _first = await UserAsync("employee-1", null, _alpha, cancellationToken);
            _last = await UserAsync("employee-2", null, _zulu, cancellationToken);
            _restricted = await UserAsync("employee-3", null, hidden, cancellationToken);
            _missing = await UserAsync("employee-4", null, null, cancellationToken);
            var team = await _store.CreateGroupAsync(
                ScimManagerDisplaySortValues.ManagerCatalog.Scope,
                new ScimGroupCreate("Group"),
                cancellationToken);

            _team = team.Id;
        }

        private async Task<string> UserAsync(
            string name,
            string? display,
            string? manager,
            CancellationToken cancellationToken
        )
        {
            var user = ScimIdentityResourceTypes.User;
            var body = new Dictionary<string, object>
            {
                ["userName"] = name,
                ["schemas"] = new[] { user.BaseSchema.Id },
            };

            if (display is not null)
            {
                body["displayName"] = display;
            }

            if (manager is not null)
            {
                body["schemas"] = new[] { user.BaseSchema.Id, ScimManagerDisplaySortValues.ManagerCatalog.Enterprise };
                body[ScimManagerDisplaySortValues.ManagerCatalog.Enterprise] =
                    new { manager = new { value = manager } };
            }

            var input = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), user);
            var result = await _store.CreateAsync(
                ScimManagerDisplaySortValues.ManagerCatalog.Scope,
                user,
                input,
                cancellationToken);

            return Assert.IsType<string>(
                result
                    .Resource
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);
        }
    }
}
