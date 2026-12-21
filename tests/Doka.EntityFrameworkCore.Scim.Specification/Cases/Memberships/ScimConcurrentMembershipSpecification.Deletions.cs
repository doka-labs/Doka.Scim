namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimConcurrentMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_AddAgainstTheDeletionOfTheMember_RemovesTheUserAndLeavesNoMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await DeleteMemberLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        Assert.Null(await lab.FindAsync(ScimIdentityResourceTypes.User, lab.User));
        var group = await lab.FindAsync(ScimIdentityResourceTypes.Group, lab.Group);
        Assert.NotNull(group);
        Assert.False(group.Resource.TryGetProperty("members", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_AddAgainstTheDeletionOfTheMember_AdvancesTheGroupByTheCommittedWrites(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await DeleteMemberLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        var added = await lab.RaceAsync();

        // Assert
        var group = await lab.FindAsync(ScimIdentityResourceTypes.Group, lab.Group);
        Assert.Equal(ScimConcurrentMembershipValues.AfterDeletion[added].Group, group?.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_AddAgainstTheDeletionOfTheMember_JournalsTheDeletionAfterTheCommittedWrites(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await DeleteMemberLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        var added = await lab.RaceAsync();

        // Assert
        var changes = await lab.ReadChangesAsync();
        var deletion = Assert.Single(changes, row => row.Operation == "delete" && row.ResourceId == lab.User);
        Assert.Equal(ScimConcurrentMembershipValues.AfterDeletion[added].Deletion, deletion.Revision);
        Assert.Equal(ScimConcurrentMembershipValues.AfterDeletion[added].Changes, changes.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_AddAgainstTheDeletionOfTheMember_JournalsACommittedAddAndItsRemoval(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await DeleteMemberLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        var added = await lab.RaceAsync();

        // Assert
        var changes = await lab.ReadChangesAsync();
        var deletion = changes.Single(row => row.Operation == "delete" && row.ResourceId == lab.User);
        var patches = changes
            .Where(row => row.ResourceId == lab.Group && row.Revision == 2)
            .ToArray();

        Assert.Equal(ScimConcurrentMembershipValues.AfterDeletion[added].Adds, patches.Length);
        Assert.All(
            patches,
            patch => Assert.Single(
                changes,
                row => row.ResourceId == lab.User && row.Revision == 2 && row.OperationId == patch.OperationId));

        Assert.All(
            patches,
            _ => Assert.Single(
                changes,
                row => row.ResourceId == lab.Group && row.Revision == 3 && row.OperationId == deletion.OperationId));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_BothBranchesOfADiamondAtOnce_AdvanceTheUserAndTheRootTwice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await DiamondLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.DeleteBranchesAsync();

        // Assert
        var subject = await lab.ReadAsync(ScimIdentityResourceTypes.User, lab.User);
        var parent = await lab.ReadAsync(ScimIdentityResourceTypes.Group, lab.Root);
        Assert.Equal(lab.InitialUserRevision + 2, subject.Revision);
        Assert.Equal(lab.InitialRootRevision + 2, parent.Revision);
        Assert.False(subject.Resource.TryGetProperty("groups", out _));
        Assert.False(parent.Resource.TryGetProperty("members", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_BothBranchesOfADiamondAtOnce_JournalAUserRevisionInEachDeletion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await DiamondLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.DeleteBranchesAsync();

        // Assert
        var (deletes, revisions) = await lab.ReadDeletionRevisionsAsync();
        Assert.Equal(2, deletes.Count);
        Assert.Equal(2, revisions.Length);
        Assert.NotEqual(deletes[revisions[0].OperationId], deletes[revisions[1].OperationId]);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_BothBranchesOfADiamondAtOnce_JournalTheMembershipsAfterEachDeletion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await DiamondLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.DeleteBranchesAsync();

        // Assert
        var (deletes, revisions) = await lab.ReadDeletionRevisionsAsync();
        var surviving = deletes[revisions[1].OperationId];
        using var first = JsonDocument.Parse(Assert.IsType<string>(revisions[0].ReleasedValues, exactMatch: false));
        using var last = JsonDocument.Parse(Assert.IsType<string>(revisions[1].ReleasedValues, exactMatch: false));
        var firstValues = first.RootElement.GetProperty("groups.value");
        var lastValues = last.RootElement.GetProperty("groups.value");
        Assert.Equal(DiamondLab.Ordered(lab.Left, lab.Right, lab.Root), DiamondLab.Values(firstValues, "Before"));
        Assert.Equal(DiamondLab.Ordered(surviving, lab.Root), DiamondLab.Values(firstValues, "After"));
        Assert.Equal(DiamondLab.Values(firstValues, "After"), DiamondLab.Values(lastValues, "Before"));
        Assert.Empty(DiamondLab.Values(lastValues, "After"));
    }

    /// <summary>A user and a group; the user is added to the group while another writer deletes the user.</summary>
    private sealed class DeleteMemberLab
    {
        private readonly CancellationToken _cancellationToken;

        private readonly DbContextOptions _options;

        private DeleteMemberLab(
            DbContextOptions options,
            CancellationToken cancellationToken
        )
        {
            _options = options;
            _cancellationToken = cancellationToken;
        }

        internal string User { get; private set; } = string.Empty;

        internal string Group { get; private set; } = string.Empty;

        internal static async Task<DeleteMemberLab> StartAsync(
            DbContextOptions options,
            CancellationToken cancellationToken
        )
        {
            var lab = new DeleteMemberLab(options, cancellationToken);
            await using var seed = new DbContext(options);
            var store = Store(seed);
            lab.User = (await store.CreateUserAsync(
                ScimConcurrentMembershipValues.DeleteMemberLab.Scope,
                new ScimUserCreate("member"),
                cancellationToken)).Id;

            lab.Group = (await store.CreateGroupAsync(
                ScimConcurrentMembershipValues.DeleteMemberLab.Scope,
                new ScimGroupCreate("team"),
                cancellationToken)).Id;

            return lab;
        }

        /// <summary>Adds and deletes the user at the same time; returns whether the add committed.</summary>
        internal async Task<bool> RaceAsync()
        {
            var concurrent = Overlapping(_options);
            await using var deleting = new DbContext(concurrent);
            var adding = AddAsync(concurrent);
            await Task.WhenAll(
                adding,
                Store(deleting)
                    .DeleteAsync(
                        ScimConcurrentMembershipValues.DeleteMemberLab.Scope,
                        ScimIdentityResourceTypes.User,
                        User,
                        null,
                        _cancellationToken));

            return await adding;
        }

        internal async Task<ScimResourceSnapshot?> FindAsync(
            ScimResourceTypeDefinition type,
            string id
        )
        {
            await using var reader = new DbContext(_options);

            return await Store(reader)
                .GetAsync(ScimConcurrentMembershipValues.DeleteMemberLab.Scope, type, id, _cancellationToken);
        }

        internal async Task<List<ScimJournalEntry>> ReadChangesAsync()
        {
            await using var reader = new DbContext(_options);

            return await reader
                .Set<ScimJournalEntry>()
                .Where(row => row.SourceId == ScimConcurrentMembershipValues.DeleteMemberLab.Scope.SourceId
                    && row.TenantId == ScimConcurrentMembershipValues.DeleteMemberLab.Scope.TenantId
                    && row.Revision > 1)
                .ToListAsync(_cancellationToken);
        }

        private async Task<bool> AddAsync(
            DbContextOptions concurrent
        )
        {
            await using var db = new DbContext(concurrent);
            try
            {
                await Store(db)
                    .PatchAsync(
                        ScimConcurrentMembershipValues.DeleteMemberLab.Scope,
                        ScimIdentityResourceTypes.Group,
                        Group,
                        AddMember(User),
                        null,
                        _cancellationToken);

                return true;
            }
            catch (ScimProtocolException error) when (error is { Status: 400, ScimType: "invalidValue" })
            {
                return false;
            }
        }
    }

    /// <summary>
    /// A user below a left and a right group, both members of a root; both branches are deleted at once.
    /// </summary>
    private sealed class DiamondLab
    {
        private readonly CancellationToken _cancellationToken;

        private readonly DbContextOptions _options;

        private DiamondLab(
            DbContextOptions options,
            CancellationToken cancellationToken
        )
        {
            _options = options;
            _cancellationToken = cancellationToken;
        }

        internal string User { get; private set; } = string.Empty;

        internal string Left { get; private set; } = string.Empty;

        internal string Right { get; private set; } = string.Empty;

        internal string Root { get; private set; } = string.Empty;

        internal long InitialUserRevision { get; private set; }

        internal long InitialRootRevision { get; private set; }

        internal static async Task<DiamondLab> StartAsync(
            DbContextOptions options,
            CancellationToken cancellationToken
        )
        {
            var lab = new DiamondLab(options, cancellationToken);
            await using var seed = new DbContext(options);
            var store = JournaledStore(seed);
            lab.User = (await store.CreateUserAsync(
                ScimConcurrentMembershipValues.DiamondLab.Scope,
                new ScimUserCreate("member"),
                cancellationToken)).Id;

            lab.Left = await lab.CreateGroupAsync(store, "left", lab.User);
            lab.Right = await lab.CreateGroupAsync(store, "right", lab.User);
            lab.Root = await lab.CreateGroupAsync(store, "root", lab.Left, lab.Right);
            lab.InitialUserRevision = (await lab.ReadAsync(ScimIdentityResourceTypes.User, lab.User)).Revision;
            lab.InitialRootRevision = (await lab.ReadAsync(ScimConcurrentMembershipValues.DiamondLab.Groups, lab.Root))
                .Revision;

            return lab;
        }

        internal static string[] Ordered(
            params string[] ids
        ) => ids
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        /// <summary>Returns the journaled group values of one side, in ordinal order.</summary>
        internal static string[] Values(
            JsonElement field,
            string side
        ) => field.GetProperty(side)
                .ValueKind
            == JsonValueKind.Null
                ? []
                : field
                    .GetProperty(side)
                    .EnumerateArray()
                    .Select(value => value.GetString() ?? "")
                    .Order(StringComparer.Ordinal)

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();

        internal async Task DeleteBranchesAsync()
        {
            var concurrent = Overlapping(_options);
            await Task.WhenAll(DeleteAsync(concurrent, Left), DeleteAsync(concurrent, Right));
        }

        internal async Task<ScimResourceSnapshot> ReadAsync(
            ScimResourceTypeDefinition type,
            string id
        )
        {
            await using var reader = new DbContext(_options);

            return await JournaledStore(reader)
                    .GetAsync(ScimConcurrentMembershipValues.DiamondLab.Scope, type, id, _cancellationToken)
                ?? throw new InvalidOperationException("The resource of the diamond is missing.");
        }

        /// <summary>
        /// Reads the deleted group of each delete operation and the user revisions of those operations.
        /// </summary>
        internal async Task<(Dictionary<string, string> Deletes, ScimJournalEntry[] Revisions)>
            ReadDeletionRevisionsAsync()
        {
            await using var reader = new DbContext(_options);
            var changes = await reader
                .Set<ScimJournalEntry>()
                .Where(row => row.SourceId == ScimConcurrentMembershipValues.DiamondLab.Scope.SourceId
                    && row.TenantId == ScimConcurrentMembershipValues.DiamondLab.Scope.TenantId)
                .ToListAsync(_cancellationToken);

            var deletes = changes
                .Where(row => row.Operation == "delete")
                .ToDictionary(row => row.OperationId, row => row.ResourceId);

            var revisions = changes
                .Where(row => row.ResourceId == User && deletes.ContainsKey(row.OperationId))
                .OrderBy(row => row.Revision)
                .ToArray();

            return (deletes, revisions);
        }

        private static EfScimStore<DbContext> JournaledStore(
            DbContext db
        ) => new(
            db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            journalPolicy: new MembershipValuePolicy());

        private async Task DeleteAsync(
            DbContextOptions concurrent,
            string id
        )
        {
            await using var writer = new DbContext(concurrent);
            await JournaledStore(writer)
                .DeleteAsync(
                    ScimConcurrentMembershipValues.DiamondLab.Scope,
                    ScimConcurrentMembershipValues.DiamondLab.Groups,
                    id,
                    null,
                    _cancellationToken);
        }

        private async Task<string> CreateGroupAsync(
            EfScimStore<DbContext> store,
            string name,
            params string[] members
        )
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimConcurrentMembershipValues.DiamondLab.Groups.BaseSchema.Id },
                    displayName = name,
                    members = members
                        .Select(value => new { value })
                        .ToArray(),
                });

            var created = await store.CreateAsync(
                ScimConcurrentMembershipValues.DiamondLab.Scope,
                ScimConcurrentMembershipValues.DiamondLab.Groups,
                ScimResourceInputValidator.Parse(json, ScimConcurrentMembershipValues.DiamondLab.Groups),
                _cancellationToken);

            return created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created group has no id.");
        }
    }

    /// <summary>Captures the group values of users in the journal.</summary>
    private sealed class MembershipValuePolicy : ScimJournalPolicy
    {
        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => path == "groups.value";
    }
}
