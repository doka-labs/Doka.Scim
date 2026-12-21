namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimSingleComplexSearchSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimSingleComplexSearchSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines("name[givenName eq \"Ada\"]", "a")]
    [DatabaseLines("name[not (givenName pr)]", "b")]
    [DatabaseLines("not (name[givenName pr])", "b,c")]
    [DatabaseLines(ScimSingleComplexSearchValues.StaffSchema + ":job[title eq null and office pr]", "b")]
    [DatabaseLines(ScimSingleComplexSearchValues.StaffSchema + ":job[not (title eq \"Engineer\")]", "b")]
    [DatabaseLines("meta[resourceType eq \"User\" and created pr and lastModified pr]", "a,b,c")]
    [DatabaseLines("meta[location eq \"https://example.test/scim/Users/{a}\"]", "a")]
    [DatabaseLines("meta[version pr]", "a,b,c")]
    public async Task SearchAsync_SingleComplexValuePathFilter_SelectsTheMatchingOwners(
        int databaseLevel,
        int efLevel,
        string filter,
        string expected
    )
    {
        // Arrange
        await using var staff = await StaffSearch.StartAsync(Server, databaseLevel, efLevel);
        var request = staff.Request(filter);

        // Act
        var page = await staff.Search.SearchAsync(request, TestCancellationToken);

        // Assert
        var ids = staff.IdsOf(expected);
        Assert.Equal(ids.Length, page.TotalResults);
        Assert.Equal(ids, page.Resources.Select(row => row.Id));
    }

    [Theory]
    [DatabaseLines("name[givenName eq \"Ada\"]")]
    [DatabaseLines("name[not (givenName pr)]")]
    [DatabaseLines("not (name[givenName pr])")]
    [DatabaseLines(ScimSingleComplexSearchValues.StaffSchema + ":job[title eq null and office pr]")]
    [DatabaseLines(ScimSingleComplexSearchValues.StaffSchema + ":job[not (title eq \"Engineer\")]")]
    public async Task SearchAsync_StoredSubAttributeValuePath_QueriesOnlyExistingAttributeRows(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        await using var staff = await StaffSearch.StartAsync(Server, databaseLevel, efLevel);
        var request = staff.Request(filter);
        staff.Observer.Reads.Clear();

        // Act
        await staff.Search.SearchAsync(request, TestCancellationToken);

        // Assert
        Assert.Contains(
            staff.Observer.Reads,
            sql => sql.Contains("EXISTS", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("ScimAttribute", StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondPageOfACombinedValuePathFilter_CountsEveryMatchBeforePaging(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var staff = await StaffSearch.StartAsync(Server, databaseLevel, efLevel);
        var request = staff.Request("meta[resourceType eq \"User\"] and not (name[givenName pr])") with
        {
            StartIndex = 2,
            Count = 1,
        };

        // Act
        var last = await staff.Search.SearchAsync(request, TestCancellationToken);

        // Assert
        Assert.Equal(2, last.TotalResults);
        Assert.Equal(staff.IdsOf("c"), last.Resources.Select(row => row.Id));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ValuePathMatchingOnlyThroughAnUnreadableSubAttribute_SelectsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var staff = await StaffSearch.StartAsync(Server, databaseLevel, efLevel);
        var request = staff.Request("name[not (givenName pr)]") with
        {
            CanReadField = (_, path) => path != "name.familyName",
        };

        // Act
        var page = await staff.Search.SearchAsync(request, TestCancellationToken);

        // Assert
        Assert.Equal(0, page.TotalResults);
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ManagerValuePathWithAnAuthorizedVisibleManager_FindsTheStaff(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managed = await ManagedStaff.StartAsync(Server, databaseLevel, efLevel);
        var request = managed.Request([managed.ManagerId]);

        // Act
        var page = await managed.Search.SearchAsync(request, TestCancellationToken);

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Equal([managed.StaffId], page.Resources.Select(row => row.Id));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ManagerValuePathWithoutAnyManagerTarget_FindsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managed = await ManagedStaff.StartAsync(Server, databaseLevel, efLevel);
        var request = managed.Request([]);

        // Act
        var page = await managed.Search.SearchAsync(request, TestCancellationToken);

        // Assert
        Assert.Equal(0, page.TotalResults);
        Assert.Empty(page.Resources);
    }

    private static ScimFilter Parse(
        string filter
    ) => ScimFilterParser.TryParse(filter, out var expression, out _)
        ? expression
        : throw new InvalidOperationException("The filter does not parse: " + filter);

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The user has no id.");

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
    /// A staff member whose enterprise manager is named Manager Name; the search may not read the manager
    /// reference itself and resolves the display name only for the manager targets of the case.
    /// </summary>
    private sealed class ManagedStaff : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly ScimSearchContext _db;
        private readonly ScimProvisioningScope _scope = new("tenant", "source", "admin");

        private ManagedStaff(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            _db = new ScimSearchContext(
                HostBuilder<ScimSearchContext>(database, connection)
                    .UseScimStore()
                    .Options);

            Search = new EfScimIdentitySearch<ScimSearchContext>(_db, new ScimUserNamePreparation());
        }

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        internal string ManagerId { get; private set; } = string.Empty;

        internal string StaffId { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<ManagedStaff> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var managed = new ManagedStaff(database, connection);
            await managed._db.Database.EnsureCreatedAsync(TestCancellationToken);
            var store = new EfScimStore<ScimSearchContext>(
                managed._db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                []);

            managed.ManagerId = (await store.CreateUserAsync(
                managed._scope,
                new ScimUserCreate("head", DisplayName: "Manager Name"),
                TestCancellationToken)).Id;

            var type = ScimIdentityResourceTypes.User;
            var schema = ScimIdentitySchemas.EnterpriseUser.Id;
            var body = new Dictionary<string, object>
            {
                ["schemas"] = new[] { type.BaseSchema.Id, schema },
                ["userName"] = "staff",
                [schema] = new { manager = new { value = managed.ManagerId } },
            };

            managed.StaffId = IdOf(
                await store.CreateAsync(
                    managed._scope,
                    type,
                    ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type),
                    TestCancellationToken));

            return managed;
        }

        internal ScimIdentitySearchRequest Request(
            string[] targets
        ) => new(
            _scope.WithManagerDisplayAccess((_, id, _) => Task.FromResult(id == ManagerId)),
            ScimIdentityResourceTypes.User,
            Parse(ScimIdentitySchemas.EnterpriseUser.Id + ":manager[displayName eq \"Manager Name\"]"),
            "userName",
            false,
            1,
            10,
            true,
            null,
            (_, path) => path is not ("manager.value" or "manager.$ref"),
            null,
            CanReadSchema: _ => true) { ManagerDisplayTargets = new ScimManagerDisplayTargets(targets) };
    }

    /// <summary>
    /// Three users a, b and c: a has a given name and a job title, b a family name and an office, c neither; the
    /// store records every query.
    /// </summary>
    private sealed class StaffSearch : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly ScimSearchContext _db;
        private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);

        private readonly ScimProvisioningScope _scope = new(
            "tenant",
            "source",
            "admin",
            serviceBase: new Uri("https://example.test/scim/"));

        private readonly ScimResourceTypeDefinition _type;

        private StaffSearch(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            _db = new ScimSearchContext(
                HostBuilder<ScimSearchContext>(database, connection)
                    .UseScimStore()
                    .AddInterceptors(Observer)
                    .Options);

            var standard = ScimIdentityResourceTypes.User;
            _type = new ScimResourceTypeDefinition(
                standard.Name,
                standard.Endpoint,
                standard.BaseSchema,
                [new ScimSchemaExtension(ScimSingleComplexSearchValues.StaffSearch.Schema, false)]);

            Search = new EfScimIdentitySearch<ScimSearchContext>(_db, new ScimUserNamePreparation());
        }

        internal ScimQueryObserver Observer { get; } = new();

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<StaffSearch> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var staff = new StaffSearch(database, connection);
            await staff._db.Database.EnsureCreatedAsync(TestCancellationToken);
            await staff.MakeAsync("a", new { givenName = "Ada" }, new { title = "Engineer" });
            await staff.MakeAsync("b", new { familyName = "Second" }, new { office = "Office" });
            await staff.MakeAsync("c", null, null);

            return staff;
        }

        /// <summary>Builds a search for the filter; {a} in the filter stands for the id of user a.</summary>
        internal ScimIdentitySearchRequest Request(
            string filter
        ) => new(
            _scope,
            _type,
            Parse(filter.Replace("{a}", _ids["a"], StringComparison.Ordinal)),
            "userName",
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true,
            VersionVariant: new string('a', 64));

        /// <summary>Gets the ids of the users the comma-separated letters name, in that order.</summary>
        internal string[] IdsOf(
            string letters
        ) => letters
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(letter => _ids[letter])

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        private async Task MakeAsync(
            string login,
            object? name,
            object? job
        )
        {
            var fields = new Dictionary<string, object>
            {
                ["schemas"] = new[] { _type.BaseSchema.Id, ScimSingleComplexSearchValues.StaffSearch.Schema.Id },
                ["userName"] = login,
            };

            if (name is not null)
            {
                fields["name"] = name;
            }

            if (job is not null)
            {
                fields[ScimSingleComplexSearchValues.StaffSearch.Schema.Id] = new { job };
            }

            var input = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(fields), _type);
            var store = new EfScimStore<ScimSearchContext>(_db, new ScimUserNamePreparation(), TimeProvider.System, []);
            _ids[login] = IdOf(await store.CreateAsync(_scope, _type, input, TestCancellationToken));
        }
    }
}
