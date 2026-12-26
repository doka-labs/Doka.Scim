namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Runs one filter table through the database translation and through the store-free evaluator.</summary>
public abstract class ScimFilterEquivalenceSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Enterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private const int RowUsers = 40;

    protected ScimFilterEquivalenceSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines("userName eq \"ALICE\"", "alice")]
    [DatabaseLines("userName eq \"bob\"", "Bob")]
    [DatabaseLines("userName gt \"b\"", "Bob,carol,dan")]
    [DatabaseLines("userName le \"BOB\"", "alice,Bob")]
    [DatabaseLines("userName gt \"bob\"", "carol,dan")]
    [DatabaseLines("userName ge \"BOB\"", "Bob,carol,dan")]
    [DatabaseLines("userName lt \"bob\"", "alice")]
    [DatabaseLines("userName ne \"ALICE\"", "Bob,carol,dan")]
    [DatabaseLines("userName ne \"bob\"", "alice,carol,dan")]
    [DatabaseLines("userName co \"AR\"", "carol")]
    [DatabaseLines("userName co \"O\"", "Bob,carol")]
    [DatabaseLines("userName sw \"B\"", "Bob")]
    [DatabaseLines("userName sw \"b\"", "Bob")]
    [DatabaseLines("userName ew \"OB\"", "Bob")]
    [DatabaseLines("userName ew \"N\"", "dan")]
    [DatabaseLines("userName co \"\"", "alice,Bob,carol,dan")]
    [DatabaseLines("userName sw \"\"", "alice,Bob,carol,dan")]
    [DatabaseLines("userName ew \"\"", "alice,Bob,carol,dan")]
    [DatabaseLines("userName co \" \"", "")]
    [DatabaseLines("userName sw \" \"", "")]
    [DatabaseLines("userName ew \" \"", "")]
    [DatabaseLines("userName co \"\\uFF22\\uFF2F\"", "Bob")]
    [DatabaseLines("userName sw \"\\uFF22\\uFF4F\"", "Bob")]
    [DatabaseLines("userName ew \"\\uFF4F\\uFF22\"", "Bob")]
    [DatabaseLines("userName co \"\\u0007\"", "")]
    [DatabaseLines("userName sw \"\\u0007\"", "")]
    [DatabaseLines("userName ew \"\\u0007\"", "")]
    [DatabaseLines("externalId eq \"ext-1\"", "Bob")]
    [DatabaseLines("externalId eq \"EXT-1\"", "")]
    [DatabaseLines("externalId eq \"Ext-1\"", "alice")]
    [DatabaseLines("externalId eq \"ext-\"", "")]
    [DatabaseLines("not (externalId eq \"ext-1\")", "alice,carol,dan")]
    [DatabaseLines("externalId eq \"ext-1\" or userName eq \"dan\"", "Bob,dan")]
    [DatabaseLines("externalId sw \"Ext\"", "alice")]
    [DatabaseLines("displayName eq \"ALICE example\"", "alice")]
    [DatabaseLines("displayName eq \"Alice Exam\"", "")]
    [DatabaseLines("displayName co \"EXAMPLE\"", "alice,Bob")]
    [DatabaseLines("displayName sw \"bob\"", "Bob")]
    [DatabaseLines("displayName ew \"Example\"", "alice,Bob")]
    [DatabaseLines("displayName ne \"Alice Example\"", "Bob")]
    [DatabaseLines("not (displayName eq \"Alice Example\")", "Bob,carol,dan")]
    [DatabaseLines("title pr", "alice,Bob,dan")]
    [DatabaseLines("not (title pr)", "carol")]
    [DatabaseLines("title eq \"engineer\" or active eq true", "alice,Bob,dan")]
    [DatabaseLines("active eq true", "alice,dan")]
    [DatabaseLines("active eq false", "Bob")]
    [DatabaseLines("displayName pr and not (displayName co \"bob\")", "alice")]
    [DatabaseLines("emails[type eq \"work\" and value co \"home\"]", "Bob")]
    [DatabaseLines("emails[type eq \"work\" and value co \"work\"]", "alice,carol")]
    [DatabaseLines("emails.type eq \"work\" and emails.value co \"home\"", "alice,Bob")]
    [DatabaseLines("emails[primary eq true]", "alice")]
    [DatabaseLines("emails.value ew \"WORK.EXAMPLE\"", "alice,Bob,carol")]
    [DatabaseLines("name.givenName eq \"alice\"", "alice")]
    [DatabaseLines("name.familyName pr", "alice")]
    [DatabaseLines(Enterprise + ":employeeNumber gt \"150\"", "carol")]
    [DatabaseLines(Enterprise + ":employeeNumber pr", "alice,carol")]
    public async Task Filter_CaseOfTheTable_SelectsTheExpectedUsersInTheDatabaseAndInTheEvaluator(
        int databaseLevel,
        int efLevel,
        string text,
        string expected
    )
    {
        // Arrange
        await using var table = await FilterTable.StartAsync(Server, databaseLevel, efLevel, "Equal_", null);
        var stored = await table.CreateAsync(Users());
        var filter = Parse(text);
        var evaluator = new ScimFilterEvaluator(new ScimUserNamePreparation());

        // Act
        var page = await table.Search.SearchAsync(Request(filter), TestCancellationToken);
        var matches = evaluator.Bind(filter, ScimIdentityResourceTypes.User);

        // Assert
        var wanted = Sorted(expected.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(wanted, Sorted(page.Resources.Select(resource => stored[resource.Id].UserName)));
        Assert.Equal(
            wanted,
            Sorted(
                stored
                    .Values
                    .Where(user => matches(user.Resource))
                    .Select(user => user.UserName)));

        Assert.Equal(
            wanted.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Length,
            page.TotalResults);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SortedByUserNamesDifferingInCase_OrdersThemWithoutCase(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        await using var table = await FilterTable.StartAsync(Server, databaseLevel, efLevel, "Case_", null);
        var stored = await table.CreateAsync(Users());

        // Act
        var page = await table.Search.SearchAsync(
            Request(null) with { Descending = descending },
            TestCancellationToken);

        // Assert
        string[] ascending = ["alice", "Bob", "carol", "dan"];
        Assert.Equal(
            descending
                ? ascending.Reverse()
                : ascending,
            page.Resources.Select(resource => stored[resource.Id].UserName));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_WithoutAFilter_ReadsAtLeastOneRowPerUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var counter = new ScimRowCounter();
        await using var table = await FilterTable.StartAsync(Server, databaseLevel, efLevel, "Rows_", counter);
        await table.CreateAsync(NumberedUsers());
        counter.Start();

        // Act
        var all = await table.Search.SearchAsync(Request(null), TestCancellationToken);

        // Assert
        var unfiltered = counter.Stop();
        Assert.Equal(RowUsers, all.TotalResults);
        Assert.True(unfiltered >= RowUsers, $"The counter saw {unfiltered} rows for {RowUsers} users.");
    }

    [Theory]
    [DatabaseLines("userName eq \"user-07\"")]
    [DatabaseLines("emails[type eq \"work\" and value eq \"user-07@work.example\"]")]
    public async Task SearchAsync_SelectiveFilter_FindsTheUserReadingFewerRowsThanTheUsersItRejects(
        int databaseLevel,
        int efLevel,
        string text
    )
    {
        // Arrange
        var counter = new ScimRowCounter();
        await using var table = await FilterTable.StartAsync(Server, databaseLevel, efLevel, "Rows_", counter);
        await table.CreateAsync(NumberedUsers());
        var filter = Parse(text);
        counter.Start();

        // Act
        var page = await table.Search.SearchAsync(Request(filter), TestCancellationToken);

        // Assert
        var filtered = counter.Stop();
        Assert.True(filtered < RowUsers, $"The filtered search read {filtered} rows for one of {RowUsers} users.");
        Assert.Equal(
            "user-07",
            Assert.Single(page.Resources)
                .UserName);
    }

    private static ScimFilter Parse(
        string text
    ) => ScimFilterParser.TryParse(text, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The filter does not parse: " + text);

    private static ScimIdentitySearchRequest Request(
        ScimFilter? filter
    ) => new(
        ScimFilterEquivalenceValues.Client,
        ScimIdentityResourceTypes.User,
        filter,
        "userName",
        false,
        1,
        100,
        true,
        null,
        (_, _) => true,
        null,
        CanReadSchema: _ => true);

    private static string Sorted(
        IEnumerable<string> userNames
    ) => string.Join(",", userNames.Order(StringComparer.Ordinal));

    /// <summary>Builds users user-00 to user-39, each with a work and a home email.</summary>
    private static Dictionary<string, object>[] NumberedUsers() => Enumerable
        .Range(0, RowUsers)
        .Select(index =>
        {
            var name = FormattableString.Invariant($"user-{index:00}");

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["schemas"] = new[] { ScimIdentitySchemas.User.Id },
                ["userName"] = name,
                ["displayName"] = "Display " + name,
                ["emails"] = new object[]
                {
                    new
                    {
                        value = name + "@work.example",
                        type = "work",
                    },
                    new
                    {
                        value = name + "@home.example",
                        type = "home",
                    },
                },
            };
        })

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static Dictionary<string, object>[] Users() =>
    [
        new(StringComparer.Ordinal)
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id, Enterprise },
            ["userName"] = "alice",
            ["externalId"] = "Ext-1",
            ["displayName"] = "Alice Example",
            ["title"] = "Engineer",
            ["active"] = true,
            ["name"] = new
            {
                givenName = "Alice",
                familyName = "Archer",
            },
            ["emails"] = new object[]
            {
                new
                {
                    value = "alice@work.example",
                    type = "work",
                    primary = true,
                },
                new
                {
                    value = "alice@home.example",
                    type = "home",
                },
            },
            [Enterprise] = new { employeeNumber = "100" },
        },
        new(StringComparer.Ordinal)
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id },
            ["userName"] = "Bob",
            ["externalId"] = "ext-1",
            ["displayName"] = "bob example",
            ["title"] = "engineer",
            ["active"] = false,
            ["name"] = new { givenName = "Bob" },
            ["emails"] = new object[]
            {
                new
                {
                    value = "bob@home.example",
                    type = "work",
                },
                new
                {
                    value = "bob@work.example",
                    type = "home",
                },
            },
        },
        new(StringComparer.Ordinal)
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id, Enterprise },
            ["userName"] = "carol",
            ["emails"] = new object[]
            {
                new
                {
                    value = "carol@work.example",
                    type = "work",
                },
            },
            [Enterprise] = new { employeeNumber = "200" },
        },
        new(StringComparer.Ordinal)
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id },
            ["userName"] = "dan",
            ["title"] = "Manager",
            ["active"] = true,
        },
    ];

    /// <summary>A user store and its search on the database of one case.</summary>
    private sealed class FilterTable : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly ScimSearchContext _db;
        private readonly EfScimStore<ScimSearchContext> _store;

        private FilterTable(
            ScimTestDatabase database,
            DbConnection connection,
            string prefix,
            IInterceptor? interceptor
        )
        {
            _database = database;
            _connection = connection;
            var builder = new DbContextOptionsBuilder<ScimSearchContext>();
            database.UseHost(builder, connection);
            var options = builder.UseScimStore(prefix);
            _db = new ScimSearchContext(
                (interceptor is null
                    ? options
                    : options.AddInterceptors(interceptor)).Options);

            var names = new ScimUserNamePreparation();
            _store = new EfScimStore<ScimSearchContext>(_db, names, TimeProvider.System, []);
            Search = new EfScimIdentitySearch<ScimSearchContext>(_db, names);
        }

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<FilterTable> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            string prefix,
            IInterceptor? interceptor
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var table = new FilterTable(database, connection, prefix, interceptor);
            await table._db.Database.EnsureCreatedAsync(TestCancellationToken);

            return table;
        }

        /// <summary>Creates the users and returns their user names and stored representations by id.</summary>
        internal async Task<Dictionary<string, StoredUser>> CreateAsync(
            Dictionary<string, object>[] users
        )
        {
            var type = ScimIdentityResourceTypes.User;
            var stored = new Dictionary<string, StoredUser>(StringComparer.Ordinal);
            foreach (var body in users)
            {
                var created = await _store.CreateAsync(
                    ScimFilterEquivalenceValues.Client,
                    type,
                    ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type),
                    TestCancellationToken);

                var id = created
                        .Resource
                        .GetProperty("id")
                        .GetString()
                    ?? throw new InvalidOperationException("The user has no id.");

                stored.Add(id, new StoredUser((string)body["userName"], created.Resource));
            }

            return stored;
        }
    }

    /// <summary>The user name and the stored representation of one user.</summary>
    private sealed record StoredUser(
        string UserName,
        JsonElement Resource
    );
}
