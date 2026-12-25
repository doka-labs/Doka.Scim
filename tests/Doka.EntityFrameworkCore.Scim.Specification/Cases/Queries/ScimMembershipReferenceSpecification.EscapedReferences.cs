namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipReferenceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_InventoriesWithASourceShapedAllocator_GetDistinctIds(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var escaped = await EscapedCollections.StartAsync(Server, databaseLevel, efLevel);
        var east = await escaped.CreatePairAsync(escaped.East, TestCancellationToken);

        // Act
        var west = await escaped.CreatePairAsync(escaped.West, TestCancellationToken);

        // Assert
        Assert.NotEqual(east.UserId, west.UserId);
        Assert.NotEqual(east.GroupId, west.GroupId);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroupAsync_GroupBelowAnEscapedEndpoint_ReturnsItsDisplayName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var escaped = await EscapedCollections.StartAsync(Server, databaseLevel, efLevel);
        var pair = await escaped.CreatePairAsync(escaped.East, TestCancellationToken);

        // Act
        var team = await escaped.Store.GetGroupAsync(escaped.East, pair.GroupId, TestCancellationToken);

        // Assert
        Assert.Equal("Team", team?.DisplayName);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_GroupWithAnEscapedMemberReference_ReturnsItsNormalForm(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var escaped = await EscapedCollections.StartAsync(Server, databaseLevel, efLevel);
        var pair = await escaped.CreatePairAsync(escaped.East, TestCancellationToken);

        // Act
        var team = await escaped.Store.GetAsync(escaped.East, escaped.Group, pair.GroupId, TestCancellationToken);

        // Assert
        Assert.Equal(
            escaped
                .MemberAddress(pair.UserId)
                .Replace("%3a", "%3A", StringComparison.Ordinal),
            SingleReference(team, "members"));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_MemberOfAGroupBelowAnEscapedEndpoint_ReferencesTheGroupWithTheEndpointSpelling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var escaped = await EscapedCollections.StartAsync(Server, databaseLevel, efLevel);
        var pair = await escaped.CreatePairAsync(escaped.East, TestCancellationToken);

        // Act
        var member = await escaped.Store.GetAsync(escaped.East, escaped.User, pair.UserId, TestCancellationToken);

        // Assert
        Assert.Equal(
            ScimMembershipReferenceValues.ServiceRoot.AbsoluteUri
            + escaped.Group.Endpoint.TrimStart('/')
            + "/"
            + Uri.EscapeDataString(pair.GroupId),
            SingleReference(member, "groups"));
    }

    [Theory]
    [DatabaseLines("members", "eq", "{address}")]
    [DatabaseLines("members", "eq", "{alias}")]
    [DatabaseLines("members", "le", "{alias}")]
    [DatabaseLines("members", "co", "%3APeople/")]
    [DatabaseLines("groups", "eq", "{address}")]
    [DatabaseLines("groups", "eq", "{alias}")]
    [DatabaseLines("groups", "le", "{alias}")]
    [DatabaseLines("groups", "co", "%3aUnits/")]
    [DatabaseLines("groups", "co", "/%54eams")]
    public async Task SearchAsync_ReferenceMatchingTheWireSpellingOrItsCanonicalForm_FindsTheOwner(
        int databaseLevel,
        int efLevel,
        string path,
        string op,
        string literal
    )
    {
        // Arrange
        await using var escaped = await EscapedCollections.StartAsync(Server, databaseLevel, efLevel);
        var target = await escaped.ArrangeBothInventoriesAsync(TestCancellationToken);

        // Act
        var result = await escaped.SearchAsync(escaped.East, target, path, op, literal, TestCancellationToken);

        // Assert
        Assert.Equal(1, result.TotalResults);
        Assert.Equal(
            target.OwnerOf(path),
            Assert.Single(result.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("members", "east", "gt", "{alias}")]
    [DatabaseLines("members", "east", "co", "%3aPeople/")]
    [DatabaseLines("members", "east", "co", "/%54eams")]
    [DatabaseLines("members", "east", "co", "/Teams")]
    [DatabaseLines("members", "west", "eq", "{address}")]
    [DatabaseLines("members", "west", "eq", "{alias}")]
    [DatabaseLines("groups", "east", "gt", "{alias}")]
    [DatabaseLines("groups", "east", "co", "%3AUnits/")]
    [DatabaseLines("groups", "east", "co", "/Teams")]
    [DatabaseLines("groups", "west", "eq", "{address}")]
    [DatabaseLines("groups", "west", "eq", "{alias}")]
    public async Task SearchAsync_ReferenceNotEquivalentOrOfAnotherInventory_FindsNothing(
        int databaseLevel,
        int efLevel,
        string path,
        string source,
        string op,
        string literal
    )
    {
        // Arrange
        await using var escaped = await EscapedCollections.StartAsync(Server, databaseLevel, efLevel);
        var target = await escaped.ArrangeBothInventoriesAsync(TestCancellationToken);
        var scope = escaped.Grant(source);

        // Act
        var result = await escaped.SearchAsync(scope, target, path, op, literal, TestCancellationToken);

        // Assert
        Assert.Equal(0, result.TotalResults);
        Assert.Empty(result.Resources);
    }

    [Theory]
    [DatabaseLines("members", "ScimGroupMembers")]
    [DatabaseLines("groups", "ScimGroupAffiliations")]
    public async Task SearchAsync_CollectionReference_CountsThroughItsMembershipTable(
        int databaseLevel,
        int efLevel,
        string path,
        string table
    )
    {
        // Arrange
        await using var escaped = await EscapedCollections.StartAsync(Server, databaseLevel, efLevel);
        var target = await escaped.ArrangeBothInventoriesAsync(TestCancellationToken);
        escaped.Observer.Reads.Clear();

        // Act
        await escaped.SearchAsync(escaped.East, target, path, "eq", "{address}", TestCancellationToken);

        // Assert
        Assert.Contains(escaped.Observer.Reads, sql => IsCountThrough(sql, table));
    }

    /// <summary>
    /// A user collection and a group collection whose endpoints hold percent escapes in lower case and an escaped
    /// letter, served to two inventories whose ids start with their source.
    /// </summary>
    private sealed class EscapedCollections : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _provider;
        private readonly EfScimIdentitySearch<DbContext> _search;

        private EscapedCollections(
            ScimTestDatabase database
        )
        {
            _database = database;
            Db = new DbContext(
                database
                    .UseScim(new DbContextOptionsBuilder())
                    .AddInterceptors(Observer)
                    .Options);

            var names = new ScimUserNamePreparation();
            var services = new ServiceCollection();
            services.AddSingleton(Db);
            services.AddSingleton<IScimUserNamePreparation>(names);
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton(new ScimResourceIdAllocator((_, source, kind) => source + ":" + kind));
            _provider = services.BuildServiceProvider();
            Store = EfScimStore<DbContext>.Create(_provider);
            _search = new EfScimIdentitySearch<DbContext>(Db, names);
            East = Grant("east");
            West = Grant("west");
        }

        internal ScimResourceTypeDefinition User { get; } = new("User", "/v2/Staff%3aPeople", ScimIdentitySchemas.User);

        internal ScimResourceTypeDefinition Group { get; } = new(
            "Group",
            "/v2/%54eams%3aUnits",
            ScimIdentitySchemas.Group);

        internal ScimQueryObserver Observer { get; } = new();

        private DbContext Db { get; }

        internal EfScimStore<DbContext> Store { get; }

        internal ScimProvisioningScope East { get; }

        internal ScimProvisioningScope West { get; }

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            await Db.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<EscapedCollections> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var escaped = new EscapedCollections(
                await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));

            await escaped.Db.Database.EnsureCreatedAsync(TestCancellationToken);

            return escaped;
        }

        internal ScimProvisioningScope Grant(
            string source
        ) => new(
            "tenant",
            source,
            "reader",
            serviceBase: ScimMembershipReferenceValues.ServiceRoot,
            referenceTypes: [User, Group]);

        /// <summary>Gets the absolute address of a member below the escaped user endpoint.</summary>
        internal string MemberAddress(
            string userId
        ) => new Uri(
            ScimMembershipReferenceValues.ServiceRoot,
            User.Endpoint.TrimStart('/') + "/" + Uri.EscapeDataString(userId)).AbsoluteUri;

        /// <summary>Creates a member and a group that references it by its address.</summary>
        internal async Task<EscapedPair> CreatePairAsync(
            ScimProvisioningScope scope,
            CancellationToken cancellationToken
        )
        {
            var userId = (await Store.CreateUserAsync(scope, new ScimUserCreate("member"), cancellationToken)).Id;
            var team = await Store.CreateAsync(
                scope,
                Group,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { Group.BaseSchema.Id },
                            displayName = "Team",
                            members = new[] { new Dictionary<string, string> { ["$ref"] = MemberAddress(userId) } },
                        }),
                    Group),
                cancellationToken);

            var groupId = IdOf(team);

            return new EscapedPair(
                userId,
                groupId,
                MemberAddress(userId),
                SingleReference(await Store.GetAsync(scope, User, userId, cancellationToken), "groups"));
        }

        /// <summary>Creates a pair in the east and in the west inventory and returns the east pair.</summary>
        internal async Task<EscapedPair> ArrangeBothInventoriesAsync(
            CancellationToken cancellationToken
        )
        {
            var target = await CreatePairAsync(East, cancellationToken);
            await CreatePairAsync(West, cancellationToken);

            return target;
        }

        /// <summary>
        /// Searches the owners of the reference attribute; the literal may name the address of the east pair, its
        /// canonical alias, or a raw spelling.
        /// </summary>
        internal Task<ScimIdentityPage> SearchAsync(
            ScimProvisioningScope scope,
            EscapedPair target,
            string path,
            string op,
            string literal,
            CancellationToken cancellationToken
        )
        {
            var address = target.AddressOf(path);
            if (!address.Contains("%3a", StringComparison.Ordinal)
                || !address.Contains("east%3A", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The address does not mix escape spellings.");
            }

            var alias = address
                .Replace("%3a", "%3A", StringComparison.Ordinal)
                .Replace("%54", "T", StringComparison.Ordinal);

            var value = literal
                .Replace("{address}", address, StringComparison.Ordinal)
                .Replace("{alias}", alias, StringComparison.Ordinal);

            var type = path == "members"
                ? Group
                : User;

            return _search.SearchAsync(ReferenceSearch(scope, type, path, op, value), cancellationToken);
        }
    }

    /// <summary>A member, its group, the member address the client sent and the group address the store returns.</summary>
    private sealed record EscapedPair(
        string UserId,
        string GroupId,
        string MemberReference,
        string GroupReference
    )
    {
        /// <summary>Gets the reference the attribute holds: the member address or the group address.</summary>
        internal string AddressOf(
            string path
        ) => path == "members"
            ? MemberReference
            : GroupReference;

        /// <summary>Gets the resource that holds the attribute: the group or the member.</summary>
        internal string OwnerOf(
            string path
        ) => path == "members"
            ? GroupId
            : UserId;
    }
}
