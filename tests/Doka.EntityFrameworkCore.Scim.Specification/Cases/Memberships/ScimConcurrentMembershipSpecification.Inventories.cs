using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimConcurrentMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ConcurrentAddsInSeparateInventories_CommitAtLeastOne(
        int databaseLevel,
        int efLevel,
        bool separateTenants
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);

        // Act
        var results = await lab.RaceAsync();

        // Assert
        Assert.Contains(results, result => result.Committed);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ConcurrentAddsInSeparateInventories_ReportEveryCommitAsCommitted(
        int databaseLevel,
        int efLevel,
        bool separateTenants
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);

        // Act
        var results = await lab.RaceAsync();

        // Assert
        Assert.All(
            results.Where(result => result.Committed),
            result => Assert.Equal(ScimTransactionOutcome.Committed, result.Outcome));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ConcurrentAddsInSeparateInventories_LeaveEveryLosingInventoryUnchanged(
        int databaseLevel,
        int efLevel,
        bool separateTenants
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);

        // Act
        var results = await lab.RaceAsync();

        // Assert
        var losers = Enumerable
            .Range(0, results.Length)
            .Where(index => !results[index].Committed)
            .ToArray();

        var states = await lab.ReadStatesAsync(losers);
        Assert.All(
            states,
            state =>
            {
                Assert.Equal(1, state.ParentRevision);
                Assert.False(state.ParentHasMembers);
                Assert.All(state.UserRevisions, revision => Assert.Equal(1, revision));
                Assert.All(state.UsersHaveGroups, Assert.False);
                Assert.False(state.HasLaterJournal);
            });
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_RetryOfALosingAdd_Commits(
        int databaseLevel,
        int efLevel,
        bool separateTenants
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);
        await lab.RaceAsync();

        // Act
        var retried = await lab.RetryLosersAsync();

        // Assert
        Assert.All(retried, result => Assert.True(result.Committed));
    }

    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(false, 1)]
    [DatabaseLines(true, 0)]
    [DatabaseLines(true, 1)]
    public async Task PatchAsync_ConcurrentAddsAfterTheRetry_AddOnlyTheOwnUserToEachParent(
        int databaseLevel,
        int efLevel,
        bool separateTenants,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);
        await lab.RaceAsync();

        // Act
        await lab.RetryLosersAsync();

        // Assert
        var parent = await lab.ReadParentAsync(index);
        Assert.Equal(2, parent.Revision);
        var member = Assert.Single(
            parent
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            lab.Users[index],
            member
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(false, 1)]
    [DatabaseLines(true, 0)]
    [DatabaseLines(true, 1)]
    public async Task PatchAsync_ConcurrentAddsAfterTheRetry_LinkTheOwnUserDirectlyAndThroughTheRoot(
        int databaseLevel,
        int efLevel,
        bool separateTenants,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);
        await lab.RaceAsync();

        // Act
        await lab.RetryLosersAsync();

        // Assert
        var included = await lab.ReadUserAsync(index, index);
        Assert.Equal(2, included.Revision);
        var affiliations = included
            .Resource
            .GetProperty("groups")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(2, affiliations.Length);
        var direct = Assert.Single(
            affiliations,
            item => item
                    .GetProperty("value")
                    .GetString()
                == InventoryLab.Group);

        Assert.Equal(
            "direct",
            direct
                .GetProperty("type")
                .GetString());

        var ancestor = Assert.Single(
            affiliations,
            item => item
                    .GetProperty("value")
                    .GetString()
                == InventoryLab.Root);

        Assert.Equal(
            "indirect",
            ancestor
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            lab.RootName(index),
            ancestor
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(false, 1)]
    [DatabaseLines(true, 0)]
    [DatabaseLines(true, 1)]
    public async Task PatchAsync_ConcurrentAddsAfterTheRetry_LeaveTheOtherUserOfEachInventoryUnchanged(
        int databaseLevel,
        int efLevel,
        bool separateTenants,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);
        await lab.RaceAsync();

        // Act
        await lab.RetryLosersAsync();

        // Assert
        var excluded = await lab.ReadUserAsync(index, 1 - index);
        Assert.Equal(1, excluded.Revision);
        Assert.False(excluded.Resource.TryGetProperty("groups", out _));
    }

    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(false, 1)]
    [DatabaseLines(true, 0)]
    [DatabaseLines(true, 1)]
    public async Task PatchAsync_ConcurrentAddsAfterTheRetry_JournalTheParentAndTheUserInOneOperation(
        int databaseLevel,
        int efLevel,
        bool separateTenants,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await InventoryLab.StartAsync(host.AdapterOptions, separateTenants, cancellationToken);
        await lab.RaceAsync();

        // Act
        await lab.RetryLosersAsync();

        // Assert
        var journal = await lab.ReadChangesAsync(index);
        var operation = Assert.Single(journal, row => row.ResourceId == InventoryLab.Group)
            .OperationId;

        Assert.Equal(2, journal.Count);
        Assert.Single(journal, row => row.ResourceId == lab.Users[index] && row.OperationId == operation);
    }

    private sealed record InventoryState(
        long ParentRevision,
        bool ParentHasMembers,
        long[] UserRevisions,
        bool[] UsersHaveGroups,
        bool HasLaterJournal
    );

    private sealed record AddResult(
        bool Committed,
        ScimTransactionOutcome? Outcome
    );

    /// <summary>
    /// The same parent, root and users in two inventories, of separate sources or separate tenants; both
    /// inventories add their own user to the parent at the same time.
    /// </summary>
    private sealed class InventoryLab
    {
        internal const string Group = "5b0c9e1a-2d3f-4a5b-8c6d-7e8f9a0b1c01";
        internal const string Root = "5b0c9e1a-2d3f-4a5b-8c6d-7e8f9a0b1c02";

        private readonly CancellationToken _cancellationToken;

        private readonly DbContextOptions _options;
        private readonly ScimProvisioningScope[] _scopes;
        private AddResult[] _results = [];

        private InventoryLab(
            DbContextOptions options,
            bool separateTenants,
            CancellationToken cancellationToken
        )
        {
            _options = options;
            _scopes = ScimConcurrentMembershipValues.InventoryLab.Scopes[separateTenants];
            _cancellationToken = cancellationToken;
        }

        internal string[] Users { get; } =
        [
            "5b0c9e1a-2d3f-4a5b-8c6d-7e8f9a0b1c03",
            "5b0c9e1a-2d3f-4a5b-8c6d-7e8f9a0b1c04",
        ];

        internal static async Task<InventoryLab> StartAsync(
            DbContextOptions options,
            bool separateTenants,
            CancellationToken cancellationToken
        )
        {
            var lab = new InventoryLab(options, separateTenants, cancellationToken);
            foreach (var scope in lab._scopes)
            {
                await lab.SeedAsync(scope);
            }

            return lab;
        }

        internal string RootName(
            int index
        ) => _scopes[index].TenantId + "/" + _scopes[index].SourceId;

        /// <summary>Adds the own user of each inventory to its parent, both at the same time.</summary>
        internal async Task<AddResult[]> RaceAsync()
        {
            var concurrent = Overlapping(_options);
            _results = await Task.WhenAll(
                AddAsync(concurrent, _scopes[0], Users[0]),
                AddAsync(concurrent, _scopes[1], Users[1]));

            return _results;
        }

        /// <summary>Repeats the add of every inventory whose concurrent add was rolled back.</summary>
        internal async Task<AddResult[]> RetryLosersAsync()
        {
            List<AddResult> retried = [];
            for (var index = 0; index < _results.Length; index++)
            {
                if (!_results[index].Committed)
                {
                    retried.Add(await AddAsync(_options, _scopes[index], Users[index]));
                }
            }

            return [.. retried];
        }

        internal Task<ScimResourceSnapshot> ReadParentAsync(
            int index
        ) => ReadAsync(index, ScimIdentityResourceTypes.Group, Group);

        internal Task<ScimResourceSnapshot> ReadUserAsync(
            int index,
            int user
        ) => ReadAsync(index, ScimIdentityResourceTypes.User, Users[user]);

        /// <summary>Reads the parent, the users and the later journal of each listed inventory.</summary>
        internal async Task<List<InventoryState>> ReadStatesAsync(
            int[] indexes
        )
        {
            List<InventoryState> states = [];
            foreach (var index in indexes)
            {
                var parent = await ReadParentAsync(index);
                var users = new[] { await ReadUserAsync(index, 0), await ReadUserAsync(index, 1) };
                states.Add(
                    new InventoryState(
                        parent.Revision,
                        parent.Resource.TryGetProperty("members", out _),
                        users
                            .Select(user => user.Revision)

                            // WHY: The fluent chain stays an explicit materialization instead of a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray(),
                        users
                            .Select(user => user.Resource.TryGetProperty("groups", out _))

                            // WHY: The fluent chain stays an explicit materialization instead of a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray(),
                        (await ReadChangesAsync(index)).Count > 0));
            }

            return states;
        }

        internal async Task<List<ScimJournalEntry>> ReadChangesAsync(
            int index
        )
        {
            await using var reader = new DbContext(_options);
            var scope = _scopes[index];

            return await reader
                .Set<ScimJournalEntry>()
                .Where(row => row.TenantId == scope.TenantId && row.SourceId == scope.SourceId && row.Revision > 1)
                .ToListAsync(_cancellationToken);
        }

        private static ScimBulkCreate Create(
            string id,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            object body
        ) => new(id, scope, type, ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type));

        private async Task<ScimResourceSnapshot> ReadAsync(
            int index,
            ScimResourceTypeDefinition type,
            string id
        )
        {
            await using var reader = new DbContext(_options);

            return await Store(reader)
                    .GetAsync(_scopes[index], type, id, _cancellationToken)
                ?? throw new InvalidOperationException("The resource of the inventory is missing.");
        }

        private async Task SeedAsync(
            ScimProvisioningScope scope
        )
        {
            await using var db = new DbContext(_options);
            var store = Store(db);
            var groupType = ScimIdentityResourceTypes.Group;
            var groupSchemas = new[] { groupType.BaseSchema.Id };
            await store.CreateCycleAsync(
                [
                    Create(
                        Group,
                        scope,
                        groupType,
                        new
                        {
                            schemas = groupSchemas,
                            displayName = "parent",
                        }),
                ],
                _cancellationToken);

            await store.CreateCycleAsync(
                [
                    Create(
                        Root,
                        scope,
                        groupType,
                        new
                        {
                            schemas = groupSchemas,
                            displayName = scope.TenantId + "/" + scope.SourceId,
                            members = new[]
                            {
                                new
                                {
                                    value = Group,
                                    type = "Group",
                                },
                            },
                        }),
                ],
                _cancellationToken);

            foreach (var id in Users)
            {
                var userType = ScimIdentityResourceTypes.User;
                await store.CreateCycleAsync(
                    [
                        Create(
                            id,
                            scope,
                            userType,
                            new
                            {
                                schemas = new[] { userType.BaseSchema.Id },
                                userName = id,
                            }),
                    ],
                    _cancellationToken);
            }
        }

        /// <summary>Adds the user to the parent at revision 1; a rolled-back or unknown write reports false.</summary>
        private async Task<AddResult> AddAsync(
            DbContextOptions writerOptions,
            ScimProvisioningScope scope,
            string member
        )
        {
            await using var db = new DbContext(writerOptions);
            var evidence = new ScimTransactionEvidence();
            try
            {
                await Store(db)
                    .PatchAsync(
                        scope.WithTransactionEvidence(evidence),
                        ScimIdentityResourceTypes.Group,
                        Group,
                        AddMember(member),
                        RequireFirstRevision,
                        _cancellationToken);

                return new AddResult(true, evidence.Outcome);
            }
            catch (ScimProtocolException ex) when (ex.Status == 503
                && evidence.Outcome is ScimTransactionOutcome.RolledBack or ScimTransactionOutcome.Unknown)
            {
                return new AddResult(false, evidence.Outcome);
            }
        }

        private static void RequireFirstRevision(
            ScimResourceSnapshot current
        )
        {
            if (current.Revision != 1)
            {
                throw new InvalidOperationException("The parent changed before the add.");
            }
        }
    }
}
