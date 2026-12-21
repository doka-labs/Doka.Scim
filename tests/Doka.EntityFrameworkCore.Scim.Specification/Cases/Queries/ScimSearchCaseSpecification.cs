namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Searches over four users with long shared display prefixes, a user of another tenant spelling and a group: filter
/// limits, authorization of fields and schemas, metadata, version tags, paging and typed values.
/// </summary>
public abstract partial class ScimSearchCaseSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimSearchCaseSpecification(
        TServer server
    ) : base(server) { }

    /// <summary>
    /// Prepares the session of the search connection before the lab writes; most engines need nothing.
    /// </summary>
    protected virtual Task PrepareSessionAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    private static ScimFilter Parse(
        string text
    ) => ScimFilterParser.TryParse(text, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The filter of the case does not parse.");

    private async Task<SearchLab> StartLabAsync(
        int databaseLevel,
        int efLevel
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        var lab = new SearchLab(database, connection, cancellationToken);
        await lab.Db.Database.EnsureCreatedAsync(cancellationToken);
        await PrepareSessionAsync(lab.Db, cancellationToken);
        await lab.SeedAsync();

        return lab;
    }

    /// <summary>
    /// The seeded users and group, a store and a search on one connection, and the reads it executed.
    /// </summary>
    private sealed class SearchLab : IAsyncDisposable
    {
        private readonly DbConnection _connection;

        private readonly ScimTestDatabase _database;

        internal SearchLab(
            ScimTestDatabase database,
            DbConnection connection,
            CancellationToken cancellationToken
        )
        {
            _database = database;
            _connection = connection;
            Token = cancellationToken;
            var options = new DbContextOptionsBuilder<ScimSearchContext>();
            database.UseHost(options, connection);
            Db = new ScimSearchContext(
                options
                    .UseScimStore("Query_")
                    .AddInterceptors(Observer)
                    .Options);

            var names = new ScimUserNamePreparation();
            Store = new EfScimStore<ScimSearchContext>(Db, names, TimeProvider.System, []);
            Search = new EfScimIdentitySearch<ScimSearchContext>(Db, names);
        }

        internal CancellationToken Token { get; }

        internal ScimQueryObserver Observer { get; } = new();

        internal ScimSearchContext Db { get; }

        internal EfScimStore<ScimSearchContext> Store { get; }

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        internal ScimTestDatabase Database => _database;

        internal Dictionary<string, ScimStoredResource> Users { get; } = new(StringComparer.Ordinal);

        internal string GroupId { get; private set; } = string.Empty;

        /// <summary>Gets the first page of two users sorted by display name.</summary>
        internal static ScimIdentitySearchRequest Request => new(
            ScimSearchCaseValues.SearchLab.Scope,
            ScimIdentityResourceTypes.User,
            null,
            "displayName",
            false,
            1,
            2,
            true,
            null,
            (_, _) => true,
            null);

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal string Id(
            string user
        ) => Users[user].Id;

        internal string[] Ids(
            string users
        ) => users
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(Id)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal Task<ScimIdentityPage> FindAsync(
            ScimIdentitySearchRequest request
        ) => Search.SearchAsync(request, Token);

        internal async Task SeedAsync()
        {
            string[] labels =
            [
                ScimSearchCaseValues.SearchLab.SharedPrefix + "z", ScimSearchCaseValues.SearchLab.SharedPrefix + "A",
                ScimSearchCaseValues.SearchLab.SharedPrefix + "b",
            ];

            Users["alice"] = await Store.CreateUserAsync(
                ScimSearchCaseValues.SearchLab.Scope,
                new ScimUserCreate("\uFF21lice", "E:1", labels[0], true),
                Token);

            Users["bob"] = await Store.CreateUserAsync(
                ScimSearchCaseValues.SearchLab.Scope,
                new ScimUserCreate("bob", "E:2", labels[1], false),
                Token);

            Users["carol"] = await Store.CreateUserAsync(
                ScimSearchCaseValues.SearchLab.Scope,
                new ScimUserCreate("carol", "e:1", labels[2]),
                Token);

            Users["dan"] = await Store.CreateUserAsync(
                ScimSearchCaseValues.SearchLab.Scope,
                new ScimUserCreate("dan"),
                Token);

            await Store.CreateUserAsync(
                new ScimProvisioningScope("TENANT", "source", "client"),
                new ScimUserCreate("different", "E:1", labels[0], true),
                Token);

            await CreateGroupAsync();
            await ExtendBobAsync(labels[1]);
            Db.ChangeTracker.Clear();
        }

        private async Task CreateGroupAsync()
        {
            var groupInput = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.Group.Id },
                    displayName = "Group name",
                    externalId = "E:1",
                    members = new[]
                    {
                        new
                        {
                            value = Id("alice"),
                            type = "User",
                        },
                    },
                });

            var group = await Store.CreateAsync(
                ScimSearchCaseValues.SearchLab.Scope,
                ScimIdentityResourceTypes.Group,
                ScimResourceInputValidator.Parse(groupInput, ScimIdentityResourceTypes.Group),
                Token);

            GroupId = group
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The group has no id.");
        }

        /// <summary>
        /// Gives bob a name and an Enterprise extension whose given name and organization are private.
        /// </summary>
        private async Task ExtendBobAsync(
            string label
        )
        {
            var extendedBody = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["schemas"] = new[] { ScimIdentitySchemas.User.Id, ScimSearchCaseValues.Enterprise },
                ["userName"] = "bob",
                ["externalId"] = "E:2",
                ["displayName"] = label,
                ["active"] = false,
                ["name"] = new
                {
                    familyName = "Test",
                    givenName = "Hidden",
                },
                [ScimSearchCaseValues.Enterprise] = new
                {
                    employeeNumber = "1234",
                    organization = "Hidden",
                },
            };

            var extended = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(extendedBody),
                ScimIdentityResourceTypes.User);

            await Store.ReplaceAsync(
                ScimSearchCaseValues.SearchLab.Scope,
                ScimIdentityResourceTypes.User,
                Id("bob"),
                extended,
                null,
                Token);
        }
    }
}
