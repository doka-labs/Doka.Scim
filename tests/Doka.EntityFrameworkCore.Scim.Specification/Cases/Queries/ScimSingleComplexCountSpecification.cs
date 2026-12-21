namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Counting and paging of single complex value path filters over users with a full, a partial and no name.
/// </summary>
public abstract class ScimSingleComplexCountSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string BothNames = "name[givenName eq \"Ada\" and familyName eq \"Lovelace\"]";
    private const string OtherGiven = "name[not (givenName eq \"Ada\")]";
    private const string NoAda = "not (name[givenName eq \"Ada\"])";
    private const string UserMeta = "meta[resourceType eq \"User\"]";
    private const string GroupMeta = "meta[resourceType eq \"Group\"]";

    protected ScimSingleComplexCountSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(BothNames, "both")]
    [DatabaseLines(OtherGiven, "family")]
    [DatabaseLines(NoAda, "family,absent")]
    [DatabaseLines(UserMeta, "both,given,family,absent")]
    [DatabaseLines(GroupMeta, "")]
    public async Task SearchAsync_SingleComplexFilterWithoutAPage_CountsTheMatchesWithoutResources(
        int databaseLevel,
        int efLevel,
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CountLab.StartAsync(database, cancellationToken);

        // Act
        var count = await lab.Search.SearchAsync(CountLab.Request(filter), cancellationToken);

        // Assert
        Assert.Empty(count.Resources);
        Assert.Equal(
            lab.IdsOf(expected)
                .Length,
            count.TotalResults);
    }

    [Theory]
    [DatabaseLines(BothNames)]
    [DatabaseLines(OtherGiven)]
    [DatabaseLines(NoAda)]
    [DatabaseLines(UserMeta)]
    [DatabaseLines(GroupMeta)]
    public async Task SearchAsync_SingleComplexFilterWithoutAPage_CountsInTheDatabase(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CountLab.StartAsync(database, cancellationToken);
        lab.Observer.Reads.Clear();

        // Act
        await lab.Search.SearchAsync(CountLab.Request(filter), cancellationToken);

        // Assert
        Assert.Contains(lab.Observer.Reads, sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [DatabaseLines(BothNames)]
    [DatabaseLines(OtherGiven)]
    [DatabaseLines(NoAda)]
    public async Task SearchAsync_StoredSubAttributeFilterWithoutAPage_CountsThroughExistingValueRows(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CountLab.StartAsync(database, cancellationToken);
        lab.Observer.Reads.Clear();

        // Act
        await lab.Search.SearchAsync(CountLab.Request(filter), cancellationToken);

        // Assert
        Assert.Contains(
            lab.Observer.Reads,
            sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("EXISTS", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("ScimAttributeValues", StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines(BothNames, "both")]
    [DatabaseLines(OtherGiven, "family")]
    [DatabaseLines(NoAda, "family,absent")]
    [DatabaseLines(UserMeta, "both,given,family,absent")]
    [DatabaseLines(GroupMeta, "")]
    public async Task SearchAsync_SingleComplexFilterWithAPage_ReturnsTheMatchingUsers(
        int databaseLevel,
        int efLevel,
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CountLab.StartAsync(database, cancellationToken);

        // Act
        var page = await lab.Search.SearchAsync(CountLab.Request(filter) with { Count = 10 }, cancellationToken);

        // Assert
        Assert.Equal(
            lab
                .IdsOf(expected)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            page
                .Resources
                .Select(item => item.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    /// <summary>Users with both names, with another family name, with only a family name and without a name.</summary>
    private sealed class CountLab : IAsyncDisposable
    {
        private readonly ScimSearchContext _db;

        private readonly ScimAdapterHost _host;
        private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);

        private CountLab(
            ScimAdapterHost host
        )
        {
            _host = host;
            _db = host.CreateSearchContext(Observer);
            Search = new EfScimIdentitySearch<ScimSearchContext>(_db, new ScimUserNamePreparation());
        }

        internal ScimQueryObserver Observer { get; } = new();

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<CountLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var lab = new CountLab(await ScimAdapterHost.StartAsync(database, cancellationToken));
            await lab.CreateAsync(
                "both",
                new
                {
                    givenName = "Ada",
                    familyName = "Lovelace",
                },
                cancellationToken);

            await lab.CreateAsync(
                "given",
                new
                {
                    givenName = "Ada",
                    familyName = "Other",
                },
                cancellationToken);

            await lab.CreateAsync("family", new { familyName = "Lovelace" }, cancellationToken);
            await lab.CreateAsync("absent", null, cancellationToken);

            return lab;
        }

        internal static ScimIdentitySearchRequest Request(
            string filter
        ) => new(
            ScimSingleComplexCountValues.CountLab.Scope,
            ScimIdentityResourceTypes.User,
            ScimFilterParser.TryParse(filter, out var parsed, out _)
                ? parsed
                : throw new InvalidOperationException("The filter of the case does not parse."),
            null,
            false,
            1,
            0,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true);

        internal string[] IdsOf(
            string logins
        ) => logins
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(login => _ids[login])

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        private async Task CreateAsync(
            string login,
            object? name,
            CancellationToken cancellationToken
        )
        {
            var type = ScimIdentityResourceTypes.User;
            var fields = new Dictionary<string, object>
            {
                ["schemas"] = new[] { type.BaseSchema.Id },
                ["userName"] = login,
            };

            if (name is not null)
            {
                fields["name"] = name;
            }

            var writer = new EfScimStore<ScimSearchContext>(
                _db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                []);

            var input = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(fields), type);
            var created = await writer.CreateAsync(
                ScimSingleComplexCountValues.CountLab.Scope,
                type,
                input,
                cancellationToken);

            _ids[login] = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created user has no id.");
        }
    }
}
