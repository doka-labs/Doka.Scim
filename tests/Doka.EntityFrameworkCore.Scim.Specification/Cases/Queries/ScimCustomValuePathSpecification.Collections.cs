namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomValuePathSpecification<TServer>
{
    private const string Venue = "venue";
    private const string Partner = "partner";

    [Theory]
    [DatabaseLines(Venue)]
    [DatabaseLines(Partner)]
    public async Task GetAsync_UserOfAnotherCollectionOfTheSameSchema_ReturnsNull(
        int databaseLevel,
        int efLevel,
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);

        // Act
        var read = await lab.Store.GetAsync(
            ScimCustomValuePathValues.CollectionLab.Scope,
            ScimCustomValuePathValues.CollectionLab.Plain,
            lab.Ids[other],
            cancellationToken);

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_AttributesOfAUserOfAnotherCollection_ReturnsNull(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);

        // Act
        var read = await ScimAttributeRepository.ReadAsync(
            lab.Db,
            ScimCustomValuePathValues.CollectionLab.Scope,
            lab.Ids[Venue],
            ScimCustomValuePathValues.CollectionLab.Plain,
            null,
            cancellationToken);

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_CountOfACollection_CountsOnlyItsOwnUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);

        // Act
        var count = await lab.Search.SearchAsync(CollectionLab.Request, cancellationToken);

        // Assert
        Assert.Equal(1, count.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FieldVariantOfACollection_ReturnsItsUserWithoutTheHiddenField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);

        // Act
        var page = await lab.Search.SearchAsync(lab.VariantRequest, cancellationToken);

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Equal(
            lab.Ids["site"],
            Assert.Single(page.Resources)
                .Id);

        Assert.False(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource
                .TryGetProperty("userName", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RootOverTwoCollections_ReturnsEachUserWithTheFieldsOfItsCollection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);

        // Act
        var root = await lab.Search.SearchAsync(
            [
                lab.VariantRequest, CollectionLab.Request with
                {
                    Count = 10,
                    ResourceType = ScimCustomValuePathValues.CollectionLab.Accented,
                },
            ],
            cancellationToken);

        // Assert
        Assert.Equal(2, root.TotalResults);
        var bodies = Assert
            .IsType<IReadOnlyList<ScimResourceSnapshot>>(root.Snapshots, exactMatch: false)
            .ToDictionary(
                item => item
                        .Resource
                        .GetProperty("id")
                        .GetString()
                    ?? "",
                item => item.Resource,
                StringComparer.Ordinal);

        Assert.Equal(2, bodies.Count);
        Assert.False(
            bodies[lab.Ids["site"]]
                .TryGetProperty("userName", out _));

        Assert.Equal(
            "venue",
            bodies[lab.Ids[Venue]]
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [DatabaseLines("Cafe")]
    [DatabaseLines("Caf\u00e9 ")]
    public async Task ReadAsync_HistoryUnderAnotherCollectionName_ReturnsNoEntry(
        int databaseLevel,
        int efLevel,
        string otherType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);
        await lab.DeleteVenueAsync();

        // Act
        var unrelated = await lab.Journal.ReadAsync(
            ScimCustomValuePathValues.CollectionLab.Scope,
            otherType,
            lab.Ids[Venue],
            0,
            1,
            null,
            null,
            cancellationToken);

        // Assert
        Assert.Empty(unrelated.Entries);
        Assert.False(unrelated.HasMore);
    }

    [Theory]
    [DatabaseLines("Cafe")]
    [DatabaseLines("Caf\u00e9 ")]
    public async Task EraseAsync_HistoryUnderAnotherCollectionName_ErasesNothing(
        int databaseLevel,
        int efLevel,
        string otherType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);
        await lab.DeleteVenueAsync();

        // Act
        var erased = await lab.Journal.EraseAsync(
            ScimCustomValuePathValues.CollectionLab.Scope,
            otherType,
            lab.Ids[Venue],
            1,
            cancellationToken);

        // Assert
        Assert.Equal(0, erased);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_FirstHistoryEntryOfTheDeletedVenue_ReturnsTheCreationWithMoreToCome(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);
        await lab.DeleteVenueAsync();

        // Act
        var history = await lab.ReadVenueHistoryAsync();

        // Assert
        Assert.True(history.HasMore);
        Assert.Equal(
            "create",
            Assert.Single(history.Entries)
                .Operation);
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAsync_FirstHistoryEntryOfTheDeletedVenue_LeavesOnlyTheDeletion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CollectionLab.StartAsync(database, cancellationToken);
        await lab.DeleteVenueAsync();

        // Act
        var erased = await lab.Journal.EraseAsync(
            ScimCustomValuePathValues.CollectionLab.Scope,
            ScimCustomValuePathValues.CollectionLab.Accented.Name,
            lab.Ids[Venue],
            1,
            cancellationToken);

        // Assert
        Assert.Equal(1, erased);
        var remaining = await lab.ReadVenueHistoryAsync();
        Assert.False(remaining.HasMore);
        Assert.Equal(
            "delete",
            Assert.Single(remaining.Entries)
                .Operation);
    }

    /// <summary>
    /// Three collections of the User schema whose names differ only by an accent or are path-shaped, each with one
    /// user, read by a reader that may read and erase their history.
    /// </summary>
    private sealed class CollectionLab : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;

        private readonly ScimAdapterHost _host;

        private CollectionLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            Db = host.CreateSearchContext(new ScimQueryObserver());
            var names = new ScimUserNamePreparation();
            Store = new EfScimStore<ScimSearchContext>(Db, names, TimeProvider.System, []);
            Search = new EfScimIdentitySearch<ScimSearchContext>(Db, names);
            Journal = new EfScimJournal<ScimSearchContext>(Db, Store, new CollectionAuditPolicy(), TimeProvider.System);
        }

        internal ScimSearchContext Db { get; }

        internal EfScimStore<ScimSearchContext> Store { get; }

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        internal EfScimJournal<ScimSearchContext> Journal { get; }

        internal Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);

        internal static ScimIdentitySearchRequest Request => new(
            ScimCustomValuePathValues.CollectionLab.Scope,
            ScimCustomValuePathValues.CollectionLab.Plain,
            null,
            null,
            false,
            1,
            0,
            true,
            null,
            (_, _) => true,
            null);

        /// <summary>Gets the page of the plain collection whose only visible user hides its user name.</summary>
        internal ScimIdentitySearchRequest VariantRequest => Request with
        {
            Count = 10,
            FieldVariants =
            [
                new ScimSearchFieldVariant(
                    new HashSet<string>(StringComparer.Ordinal) { Ids["site"] },
                    _ => true,
                    (_, path) => path != "userName",
                    new string('a', 64)),
            ],
        };

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<CollectionLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
            var lab = new CollectionLab(host, cancellationToken);
            await lab.CreateAsync(ScimCustomValuePathValues.CollectionLab.Plain, "site");
            await lab.CreateAsync(ScimCustomValuePathValues.CollectionLab.Accented, Venue);
            await lab.CreateAsync(ScimCustomValuePathValues.CollectionLab.Partner, Partner);

            return lab;
        }

        internal Task DeleteVenueAsync() => Store.DeleteAsync(
            ScimCustomValuePathValues.CollectionLab.Scope,
            ScimCustomValuePathValues.CollectionLab.Accented,
            Ids[Venue],
            null,
            _cancellationToken);

        internal Task<ScimJournalPage> ReadVenueHistoryAsync() => Journal.ReadAsync(
            ScimCustomValuePathValues.CollectionLab.Scope,
            ScimCustomValuePathValues.CollectionLab.Accented.Name,
            Ids[Venue],
            0,
            1,
            null,
            null,
            _cancellationToken);

        private async Task CreateAsync(
            ScimResourceTypeDefinition type,
            string login
        )
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    userName = login,
                });

            var created = await Store.CreateAsync(
                ScimCustomValuePathValues.CollectionLab.Scope,
                type,
                ScimResourceInputValidator.Parse(body, type),
                _cancellationToken);

            Ids[login] = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created user has no id.");
        }
    }

    private sealed class CollectionAuditPolicy : ScimJournalPolicy
    {
        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => scope.ActorId == "reader"
            && permission is ScimJournalAction.ReadHistory or ScimJournalAction.EraseResourceHistory;
    }
}
