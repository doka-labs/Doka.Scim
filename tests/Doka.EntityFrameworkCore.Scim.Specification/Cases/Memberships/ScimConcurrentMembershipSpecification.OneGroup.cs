namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimConcurrentMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, 200)]
    [DatabaseLines(true, 412)]
    public async Task PatchAsync_TwoConcurrentAddsToOneGroup_CommitAtLeastOneAndRejectOnlyOnAPrecondition(
        int databaseLevel,
        int efLevel,
        bool conditional,
        int highest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await OneGroupLab.StartAsync(host.AdapterOptions, conditional, cancellationToken);

        // Act
        var outcomes = await lab.RaceAsync();

        // Assert
        Assert.Equal(200, outcomes.Min());
        Assert.Equal(highest, outcomes.Max());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ConditionalAddsToOneGroup_SeeTheRevisionTheirWriterRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await OneGroupLab.StartAsync(host.AdapterOptions, true, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        Assert.All(lab.Committed, user => Assert.Equal(1L, lab.Observed[user]));
        Assert.All(lab.Rejected, user => Assert.Equal(2L, lab.Observed[user]));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ConcurrentAddsToOneGroup_AdvanceTheGroupOncePerCommittedMember(
        int databaseLevel,
        int efLevel,
        bool conditional
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await OneGroupLab.StartAsync(host.AdapterOptions, conditional, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var snapshot = await lab.ReadAsync(ScimIdentityResourceTypes.Group, lab.Group);
        Assert.Equal(1 + lab.Committed.Length, snapshot.Revision);
        Assert.Equal(
            lab
                .Committed
                .Order(StringComparer.Ordinal)
                .ToArray(),
            snapshot
                .Resource
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ConcurrentAddsToOneGroup_JournalTheGroupAndTheUserOfEachCommit(
        int databaseLevel,
        int efLevel,
        bool conditional
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await OneGroupLab.StartAsync(host.AdapterOptions, conditional, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var changes = await lab.ReadChangesAsync();
        Assert.Equal(lab.Committed.Length * 2, changes.Count);
        Assert.All(
            lab.Committed,
            user =>
            {
                var membership = Assert.Single(changes, row => row.ResourceId == user);
                Assert.Single(changes, row => row.ResourceId == lab.Group && row.OperationId == membership.OperationId);
            });
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ConcurrentAddsToOneGroup_LinkEveryCommittedUserToTheGroup(
        int databaseLevel,
        int efLevel,
        bool conditional
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await OneGroupLab.StartAsync(host.AdapterOptions, conditional, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var subjects = await lab.ReadUsersAsync(lab.Committed);
        Assert.All(subjects, subject => Assert.Equal(2, subject.Revision));
        Assert.All(
            subjects,
            subject => Assert.Equal(
                lab.Group,
                subject
                    .Resource
                    .GetProperty("groups")[0]
                    .GetProperty("value")
                    .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RejectedConditionalAdd_LeavesItsUserUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await OneGroupLab.StartAsync(host.AdapterOptions, true, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var subjects = await lab.ReadUsersAsync(lab.Rejected);
        Assert.All(subjects, subject => Assert.Equal(1, subject.Revision));
        Assert.All(subjects, subject => Assert.False(subject.Resource.TryGetProperty("groups", out _)));
    }

    /// <summary>
    /// A group and two users; both users are added to the group at the same time, optionally under a precondition
    /// that the group is still at its first revision.
    /// </summary>
    private sealed class OneGroupLab
    {
        private readonly CancellationToken _cancellationToken;
        private readonly bool _conditional;

        private readonly DbContextOptions _options;
        private readonly ScimProvisioningScope _scope;
        private int[] _outcomes = [];
        private string[] _users = [];

        private OneGroupLab(
            DbContextOptions options,
            bool conditional,
            CancellationToken cancellationToken
        )
        {
            _options = options;
            _conditional = conditional;
            _scope = new ScimProvisioningScope(
                "parallel-groups",
                ScimConcurrentMembershipValues.OneGroupLab.Sources[conditional],
                "client");

            _cancellationToken = cancellationToken;
        }

        internal string Group { get; private set; } = string.Empty;

        internal ConcurrentDictionary<string, long> Observed { get; } = new(StringComparer.Ordinal);

        internal string[] Committed => _users
            .Where((_, index) => _outcomes[index] == 200)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal string[] Rejected => _users
            .Where((_, index) => _outcomes[index] != 200)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal static async Task<OneGroupLab> StartAsync(
            DbContextOptions options,
            bool conditional,
            CancellationToken cancellationToken
        )
        {
            var lab = new OneGroupLab(options, conditional, cancellationToken);
            await using var seed = new DbContext(options);
            var store = Store(seed);
            lab.Group = (await store.CreateGroupAsync(lab._scope, new ScimGroupCreate("group"), cancellationToken)).Id;
            lab._users =
            [
                (await store.CreateUserAsync(lab._scope, new ScimUserCreate("first"), cancellationToken)).Id,
                (await store.CreateUserAsync(lab._scope, new ScimUserCreate("second"), cancellationToken)).Id,
            ];

            return lab;
        }

        /// <summary>Adds both users at the same time and returns the status of each add.</summary>
        internal async Task<int[]> RaceAsync()
        {
            var concurrent = Overlapping(_options);
            _outcomes = await Task.WhenAll(
                _users
                    .Select(user => AddAsync(concurrent, user))
                    .ToArray());

            return _outcomes;
        }

        internal async Task<ScimResourceSnapshot> ReadAsync(
            ScimResourceTypeDefinition type,
            string id
        )
        {
            await using var reader = new DbContext(_options);

            return await Store(reader)
                    .GetAsync(_scope, type, id, _cancellationToken)
                ?? throw new InvalidOperationException("The resource of the case is missing.");
        }

        internal async Task<List<ScimResourceSnapshot>> ReadUsersAsync(
            string[] users
        )
        {
            List<ScimResourceSnapshot> subjects = [];
            foreach (var user in users)
            {
                subjects.Add(await ReadAsync(ScimIdentityResourceTypes.User, user));
            }

            return subjects;
        }

        internal async Task<List<ScimJournalEntry>> ReadChangesAsync()
        {
            await using var reader = new DbContext(_options);

            return await reader
                .Set<ScimJournalEntry>()
                .Where(row => row.TenantId == _scope.TenantId && row.SourceId == _scope.SourceId && row.Revision > 1)
                .ToListAsync(_cancellationToken);
        }

        private async Task<int> AddAsync(
            DbContextOptions concurrent,
            string user
        )
        {
            await using var writer = new DbContext(concurrent);
            var preconditions = new Dictionary<bool, ScimWriteGuard?>
            {
                [true] = current => Guard(user, current),
                [false] = null,
            };

            try
            {
                await Store(writer)
                    .PatchAsync(
                        _scope,
                        ScimIdentityResourceTypes.Group,
                        Group,
                        AddMember(user),
                        preconditions[_conditional],
                        _cancellationToken);

                return 200;
            }
            catch (ScimProtocolException failure)
            {
                return failure.Status;
            }
        }

        /// <summary>Records the revision the writer read and rejects any revision after the first.</summary>
        private void Guard(
            string user,
            ScimResourceSnapshot current
        )
        {
            Observed[user] = current.Revision;
            if (current.Revision != 1)
            {
                throw new ScimProtocolException(412, null, "The group has changed.");
            }
        }
    }
}
