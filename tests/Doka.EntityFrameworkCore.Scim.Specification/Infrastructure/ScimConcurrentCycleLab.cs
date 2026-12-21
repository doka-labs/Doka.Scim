using System.Data;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A bulk cycle of two groups that contains a user, created while another writer adds the same user to an
/// independent group.
/// </summary>
internal sealed class ScimConcurrentCycleLab
{
    private static readonly ScimProvisioningScope s_scope = new("parallel-groups", "circular-bulk", "directory");
    private static readonly ScimResourceTypeDefinition s_groups = ScimIdentityResourceTypes.Group;
    private readonly CancellationToken _cancellationToken;

    private readonly DbContextOptions _options;

    private ScimConcurrentCycleLab(
        DbContextOptions options,
        CancellationToken cancellationToken
    )
    {
        _options = options;
        _cancellationToken = cancellationToken;
    }

    internal string User { get; private set; } = string.Empty;

    internal string Independent { get; private set; } = string.Empty;

    internal string First { get; } = "8a3d5c1e-0f2b-4c6d-9e7f-1a2b3c4d5e01";

    internal string Second { get; } = "8a3d5c1e-0f2b-4c6d-9e7f-1a2b3c4d5e02";

    /// <summary>Creates the user and the independent group.</summary>
    internal static async Task<ScimConcurrentCycleLab> StartAsync(
        DbContextOptions options,
        CancellationToken cancellationToken
    )
    {
        var lab = new ScimConcurrentCycleLab(options, cancellationToken);
        await using var seed = new DbContext(options);
        lab.User = (await Store(seed)
            .CreateUserAsync(s_scope, new ScimUserCreate("member"), cancellationToken)).Id;

        lab.Independent = (await Store(seed)
            .CreateGroupAsync(s_scope, new ScimGroupCreate("independent"), cancellationToken)).Id;

        return lab;
    }

    /// <summary>Creates the cycle and patches the independent group at the same time.</summary>
    internal async Task RaceAsync()
    {
        var concurrent = new DbContextOptionsBuilder(_options).AddInterceptors(new ScimConcurrentStarts())
            .Options;

        await using var component = new DbContext(concurrent);
        await using var single = new DbContext(concurrent);
        var packet = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":"""
            + """[{"op":"add","path":"members","value":[{"value":"""
            + JsonSerializer.Serialize(User)
            + "}]}]}";

        await Task.WhenAll(
            Store(component)
                .CreateCycleAsync([Group(First, Second, User), Group(Second, First)], _cancellationToken),
            Store(single)
                .PatchAsync(
                    s_scope,
                    s_groups,
                    Independent,
                    ScimPatchParser.Parse(Encoding.UTF8.GetBytes(packet), s_groups),
                    null,
                    _cancellationToken));
    }

    internal async Task<ScimResourceSnapshot> ReadUserAsync()
    {
        await using var reader = new DbContext(_options);

        return await Store(reader)
                .GetAsync(s_scope, ScimIdentityResourceTypes.User, User, _cancellationToken)
            ?? throw new InvalidOperationException("The user of the cycle is missing.");
    }

    /// <summary>Reads the group memberships of the user, keyed by group.</summary>
    internal async Task<Dictionary<string, string?>> ReadMembershipAsync() => (await ReadUserAsync())
        .Resource
        .GetProperty("groups")
        .EnumerateArray()
        .ToDictionary(
            member => member
                    .GetProperty("value")
                    .GetString()
                ?? "",
            member => member
                .GetProperty("type")
                .GetString(),
            StringComparer.Ordinal);

    /// <summary>Reads the structural paths of the membership graph that reach the user, keyed by group id.</summary>
    internal async Task<Dictionary<string, bool>> ReadPathsAsync()
    {
        await using var reader = new DbContext(_options);
        await using var view = await reader.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            _cancellationToken);

        var nodes = await reader
            .Set<ScimResourceRecord>()
            .Where(row => row.TenantId == s_scope.TenantId && row.SourceId == s_scope.SourceId)
            .Select(row => new
            {
                row.Id,
                row.StorageKey,
                row.InventoryDigest,
            })
            .ToDictionaryAsync(row => row.Id, _cancellationToken);

        var member = nodes[User];
        var paths = await reader
            .Graph<ScimMembershipGraph>()
            .InGraph(member.InventoryDigest)
            .Structural()
            .ReachableTo(member.StorageKey)
            .SelectConnections()
            .Select(path => new
            {
                path.Node.Key,
                path.IsDirect,
            })
            .ToListAsync(_cancellationToken);

        await view.CommitAsync(_cancellationToken);
        var ids = nodes.Values.ToDictionary(node => node.StorageKey, node => node.Id);

        return paths.ToDictionary(path => ids[path.Key], path => path.IsDirect, StringComparer.Ordinal);
    }

    internal async Task<List<ScimJournalEntry>> ReadJournalAsync()
    {
        await using var reader = new DbContext(_options);

        return await reader
            .Set<ScimJournalEntry>()
            .Where(row => row.SourceId == s_scope.SourceId && row.TenantId == s_scope.TenantId)
            .ToListAsync(_cancellationToken);
    }

    private static EfScimStore<DbContext> Store(
        DbContext db
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static ScimBulkCreate Group(
        string id,
        params string[] memberIds
    ) => new(
        id,
        s_scope,
        s_groups,
        ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { s_groups.BaseSchema.Id },
                    displayName = id,
                    members = memberIds
                        .Select(value => new { value })
                        .ToArray(),
                }),
            s_groups));
}
