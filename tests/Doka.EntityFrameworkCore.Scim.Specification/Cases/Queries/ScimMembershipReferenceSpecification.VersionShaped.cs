using System.Data;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipReferenceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GroupWithAVersionShapedMemberLocation_KeepsTheLocationAsTheMemberReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var collection = await VersionShapedCollection.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var team = await collection.CreateTeamAsync(TestCancellationToken);

        // Assert
        Assert.Equal(collection.Location, SingleReference(team, "members"));
    }

    [Theory]
    [DatabaseLines("https://scim.example/scim/v2/v2/Staff/")]
    [DatabaseLines("https://scim.example/scim/v9/v2/Staff/")]
    public async Task SearchAsync_MemberReferenceOfTheVersionShapedCollection_FindsTheGroup(
        int databaseLevel,
        int efLevel,
        string collectionPrefix
    )
    {
        // Arrange
        await using var collection = await VersionShapedCollection.StartAsync(Server, databaseLevel, efLevel);
        var groupId = IdOf(await collection.CreateTeamAsync(TestCancellationToken));

        // Act
        var matches = await collection.SearchMembersAsync(collectionPrefix, TestCancellationToken);

        // Assert
        Assert.Equal(1, matches.TotalResults);
        Assert.Equal(
            groupId,
            Assert.Single(matches.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("https://scim.example/scim/v2/Staff/")]
    [DatabaseLines("Staff/")]
    public async Task SearchAsync_MemberReferenceWithoutTheVersionSegmentOfTheCollection_FindsNothing(
        int databaseLevel,
        int efLevel,
        string collectionPrefix
    )
    {
        // Arrange
        await using var collection = await VersionShapedCollection.StartAsync(Server, databaseLevel, efLevel);
        await collection.CreateTeamAsync(TestCancellationToken);

        // Act
        var matches = await collection.SearchMembersAsync(collectionPrefix, TestCancellationToken);

        // Assert
        Assert.Equal(0, matches.TotalResults);
        Assert.Empty(matches.Resources);
    }

    [Theory]
    [DatabaseLines("https://scim.example/scim/v2/v2/Staff/")]
    [DatabaseLines("https://scim.example/scim/v9/v2/Staff/")]
    [DatabaseLines("https://scim.example/scim/v2/Staff/")]
    [DatabaseLines("Staff/")]
    public async Task SearchAsync_MemberReference_CountsThroughTheMembershipTable(
        int databaseLevel,
        int efLevel,
        string collectionPrefix
    )
    {
        // Arrange
        await using var collection = await VersionShapedCollection.StartAsync(Server, databaseLevel, efLevel);
        await collection.CreateTeamAsync(TestCancellationToken);
        collection.Observer.Reads.Clear();

        // Act
        await collection.SearchMembersAsync(collectionPrefix, TestCancellationToken);

        // Assert
        Assert.Contains(collection.Observer.Reads, sql => IsCountThrough(sql, "ScimGroupMembers"));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReachableTo_MemberOfTheVersionShapedCollection_HasTheGroupAsItsOnlyDirectEdge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var collection = await VersionShapedCollection.StartAsync(Server, databaseLevel, efLevel);
        var groupId = IdOf(await collection.CreateTeamAsync(TestCancellationToken));
        await using var db = new DbContext(collection.Options);

        // WHY: Repeatable read on SQL Server admits phantom rows, so a multi-step graph read refuses it there;
        // serializable is the host transaction that keeps the read stable on that engine.
        await using var transaction = await db.Database.BeginTransactionAsync(
            db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer"
                ? IsolationLevel.Serializable
                : IsolationLevel.RepeatableRead,
            TestCancellationToken);

        var nodes = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Select(row => new
            {
                row.Id,
                row.StorageKey,
                row.InventoryDigest,
            })
            .ToDictionaryAsync(row => row.Id, TestCancellationToken);

        var graph = db
            .Graph<ScimMembershipGraph>()
            .InGraph(nodes[collection.UserId].InventoryDigest)
            .Structural();

        // Act
        var edges = await graph
            .ReachableTo(nodes[collection.UserId].StorageKey)
            .SelectConnections()
            .Select(path => new
            {
                path.Node.Key,
                path.IsDirect,
            })
            .ToListAsync(TestCancellationToken);

        // Assert
        var edge = Assert.Single(edges);
        Assert.True(edge.IsDirect);
        Assert.Equal(nodes[groupId].StorageKey, edge.Key);
        await transaction.CommitAsync(TestCancellationToken);
    }

    /// <summary>
    /// A user collection whose endpoint begins with a version segment, so its member location carries that segment
    /// twice below the service root; a second collection of the same schema lives at the plain endpoint.
    /// </summary>
    private sealed class VersionShapedCollection : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ScimUserNamePreparation _names = new();
        private readonly ScimProvisioningScope _scope;
        private readonly ScimResourceTypeDefinition _user = new("User", "/v2/Staff", ScimIdentitySchemas.User);
        private string? _userId;

        private VersionShapedCollection(
            ScimTestDatabase database
        )
        {
            _database = database;
            Options = database
                .UseScim(new DbContextOptionsBuilder())
                .AddInterceptors(Observer)
                .Options;

            var employee = new ScimResourceTypeDefinition("Employee", "/Staff", ScimIdentitySchemas.User);
            _scope = new ScimProvisioningScope(
                "tenant",
                "staff",
                "writer",
                serviceBase: ScimMembershipReferenceValues.ServiceRoot,
                referenceTypes: [_user, employee, ScimIdentityResourceTypes.Group]);
        }

        internal ScimQueryObserver Observer { get; } = new();

        internal DbContextOptions Options { get; }

        internal string UserId => _userId ?? throw new InvalidOperationException("The member was not created.");

        /// <summary>Gets the absolute location of the member below the version-shaped endpoint.</summary>
        internal string Location => new Uri(
            ScimMembershipReferenceValues.ServiceRoot,
            _user.Endpoint.TrimStart('/') + "/" + Uri.EscapeDataString(UserId)).AbsoluteUri;

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        internal static async Task<VersionShapedCollection> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var collection = new VersionShapedCollection(
                await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));

            await collection.CreateMemberAsync(TestCancellationToken);

            return collection;
        }

        /// <summary>Creates a group that references the member by its location.</summary>
        internal async Task<ScimResourceSnapshot> CreateTeamAsync(
            CancellationToken cancellationToken
        )
        {
            var group = ScimIdentityResourceTypes.Group;
            await using var setup = new DbContext(Options);

            return await new EfScimStore<DbContext>(setup, _names, TimeProvider.System, []).CreateAsync(
                _scope,
                group,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { group.BaseSchema.Id },
                            displayName = "Team",
                            members = new[] { new Dictionary<string, string> { ["$ref"] = Location } },
                        }),
                    group),
                cancellationToken);
        }

        /// <summary>
        /// Searches groups whose member reference equals the collection prefix followed by the member id.
        /// </summary>
        internal async Task<ScimIdentityPage> SearchMembersAsync(
            string collectionPrefix,
            CancellationToken cancellationToken
        )
        {
            await using var db = new DbContext(Options);
            var request = ReferenceSearch(
                _scope,
                ScimIdentityResourceTypes.Group,
                "members",
                "eq",
                collectionPrefix + UserId);

            return await new EfScimIdentitySearch<DbContext>(db, _names).SearchAsync(request, cancellationToken);
        }

        private async Task CreateMemberAsync(
            CancellationToken cancellationToken
        )
        {
            await using var setup = new DbContext(Options);
            await setup.Database.EnsureCreatedAsync(cancellationToken);
            var member = await new EfScimStore<DbContext>(setup, _names, TimeProvider.System, []).CreateAsync(
                _scope,
                _user,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { _user.BaseSchema.Id },
                            userName = "member",
                        }),
                    _user),
                cancellationToken);

            _userId = IdOf(member);
            if (Location != "https://scim.example/scim/v2/v2/Staff/" + _userId)
            {
                throw new InvalidOperationException("The member location does not repeat the version segment.");
            }
        }
    }
}
