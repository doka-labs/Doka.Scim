namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimConcurrentMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task AddAsync_TwoGroupsTakingOneUserAtOnce_AdvanceTheUserOncePerGroup(
        int databaseLevel,
        int efLevel,
        int groupsToCreate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await SharedUserLab.StartAsync(host.AdapterOptions, groupsToCreate, cancellationToken);

        // Act
        var groups = await lab.RaceAsync();

        // Assert
        var subject = await lab.ReadAsync(ScimIdentityResourceTypes.User, lab.User);
        Assert.Equal(3, subject.Revision);
        Assert.Equal(
            groups
                .Order(StringComparer.Ordinal)
                .ToArray(),
            subject
                .Resource
                .GetProperty("groups")
                .EnumerateArray()
                .Select(item => item
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task AddAsync_TwoGroupsTakingOneUserAtOnce_GiveEachGroupTheUserAsItsOnlyMember(
        int databaseLevel,
        int efLevel,
        int groupsToCreate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await SharedUserLab.StartAsync(host.AdapterOptions, groupsToCreate, cancellationToken);

        // Act
        var groups = await lab.RaceAsync();

        // Assert
        var targets = await lab.ReadGroupsAsync(groups);
        Assert.All(
            targets,
            target =>
            {
                var member = Assert.Single(
                    target
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray());

                Assert.Equal(
                    lab.User,
                    member
                        .GetProperty("value")
                        .GetString());
            });
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task AddAsync_TwoGroupsTakingOneUserAtOnce_CreateNewGroupsAtTheFirstRevisionAndPatchTheOthers(
        int databaseLevel,
        int efLevel,
        int groupsToCreate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await SharedUserLab.StartAsync(host.AdapterOptions, groupsToCreate, cancellationToken);

        // Act
        var groups = await lab.RaceAsync();

        // Assert
        var created = await lab.ReadGroupsAsync(groups[..groupsToCreate]);
        var patched = await lab.ReadGroupsAsync(groups[groupsToCreate..]);
        Assert.All(created, target => Assert.Equal(1, target.Revision));
        Assert.All(patched, target => Assert.Equal(2, target.Revision));
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task AddAsync_TwoGroupsTakingOneUserAtOnce_JournalEachGroupWithAUserRevision(
        int databaseLevel,
        int efLevel,
        int groupsToCreate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await SharedUserLab.StartAsync(host.AdapterOptions, groupsToCreate, cancellationToken);

        // Act
        var groups = await lab.RaceAsync();

        // Assert
        var changes = await lab.ReadChangesAsync(groups[..groupsToCreate]);
        Assert.Equal(4, changes.Count);
        Assert.All(
            groups,
            group =>
            {
                var operation = Assert.Single(changes, row => row.ResourceId == group)
                    .OperationId;

                Assert.Single(changes, row => row.ResourceId == lab.User && row.OperationId == operation);
            });
    }

    /// <summary>
    /// A user and two groups that take the user at the same time; the first groups are created with the user as
    /// member, the others exist and receive the user by a patch.
    /// </summary>
    private sealed class SharedUserLab
    {
        private readonly CancellationToken _cancellationToken;
        private readonly string[] _groups = new string[2];
        private readonly int _groupsToCreate;

        private readonly DbContextOptions _options;
        private readonly ScimProvisioningScope _scope;

        private SharedUserLab(
            DbContextOptions options,
            int groupsToCreate,
            CancellationToken cancellationToken
        )
        {
            _options = options;
            _groupsToCreate = groupsToCreate;
            _scope = new ScimProvisioningScope(
                "parallel-groups",
                "shared-user-" + groupsToCreate.ToString(CultureInfo.InvariantCulture),
                "client");

            _cancellationToken = cancellationToken;
        }

        internal string User { get; private set; } = string.Empty;

        internal static async Task<SharedUserLab> StartAsync(
            DbContextOptions options,
            int groupsToCreate,
            CancellationToken cancellationToken
        )
        {
            var lab = new SharedUserLab(options, groupsToCreate, cancellationToken);
            await using var seed = new DbContext(options);
            var store = Store(seed);
            lab.User = (await store.CreateUserAsync(lab._scope, new ScimUserCreate("shared"), cancellationToken)).Id;

            // WHY: Existing type bindings keep the first-group bootstrap from serializing two creates.
            await store.CreateGroupAsync(lab._scope, new ScimGroupCreate("catalog-witness"), cancellationToken);
            for (var index = groupsToCreate; index < lab._groups.Length; index++)
            {
                lab._groups[index] = (await store.CreateGroupAsync(
                    lab._scope,
                    new ScimGroupCreate($"group-{index}"),
                    cancellationToken)).Id;
            }

            return lab;
        }

        /// <summary>Creates or patches both groups at the same time and returns their ids.</summary>
        internal async Task<string[]> RaceAsync()
        {
            var concurrent = Overlapping(_options);

            return await Task.WhenAll(
                Enumerable
                    .Range(0, _groups.Length)
                    .Select(index => TakeAsync(concurrent, index))
                    .ToArray());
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

        internal async Task<List<ScimResourceSnapshot>> ReadGroupsAsync(
            string[] groups
        )
        {
            List<ScimResourceSnapshot> targets = [];
            foreach (var group in groups)
            {
                targets.Add(await ReadAsync(ScimConcurrentMembershipValues.SharedUserLab.Groups, group));
            }

            return targets;
        }

        /// <summary>Reads the later journal of the scope and the creation entries of the created groups.</summary>
        internal async Task<List<ScimJournalEntry>> ReadChangesAsync(
            string[] createdGroups
        )
        {
            await using var reader = new DbContext(_options);

            return await reader
                .Set<ScimJournalEntry>()
                .Where(row => row.TenantId == _scope.TenantId
                    && row.SourceId == _scope.SourceId
                    && (row.Revision > 1 || createdGroups.Contains(row.ResourceId)))
                .ToListAsync(_cancellationToken);
        }

        private async Task<string> TakeAsync(
            DbContextOptions concurrent,
            int index
        )
        {
            await using var db = new DbContext(concurrent);
            if (index < _groupsToCreate)
            {
                var body = JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimConcurrentMembershipValues.SharedUserLab.Groups.BaseSchema.Id },
                        displayName = $"group-{index}",
                        members = new[] { new { value = User } },
                    });

                var created = await Store(db)
                    .CreateAsync(
                        _scope,
                        ScimConcurrentMembershipValues.SharedUserLab.Groups,
                        ScimResourceInputValidator.Parse(body, ScimConcurrentMembershipValues.SharedUserLab.Groups),
                        _cancellationToken);

                return created
                        .Resource
                        .GetProperty("id")
                        .GetString()
                    ?? throw new InvalidOperationException("The created group has no id.");
            }

            await Store(db)
                .PatchAsync(
                    _scope,
                    ScimConcurrentMembershipValues.SharedUserLab.Groups,
                    _groups[index],
                    AddMember(User),
                    null,
                    _cancellationToken);

            return _groups[index];
        }
    }
}
