using System.Data;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Two stores under different table prefixes in one database, each seeded with a group whose member is a user; the
/// membership graph of each store must see only its own tables.
/// </summary>
internal sealed class ScimMembershipPrefixLab : IAsyncDisposable
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "client");
    private readonly CancellationToken _cancellationToken;

    private readonly List<IAsyncDisposable> _owned = [];
    private PrefixedStore? _first;
    private PrefixedStore? _second;

    private ScimMembershipPrefixLab(
        CancellationToken cancellationToken
    )
    {
        _cancellationToken = cancellationToken;
    }

    internal PrefixedStore First => _first ?? throw new InvalidOperationException("The first store is not open.");

    internal PrefixedStore Second => _second ?? throw new InvalidOperationException("The second store is not open.");

    public async ValueTask DisposeAsync()
    {
        foreach (var owned in Enumerable
            .Reverse(_owned)
            .ToArray())
        {
            await owned.DisposeAsync();
        }
    }

    internal static async Task<ScimMembershipPrefixLab> StartAsync(
        DbContextOptionsBuilder nativeOptions,
        CancellationToken cancellationToken
    )
    {
        var lab = new ScimMembershipPrefixLab(cancellationToken);
        lab._first = await lab.OpenAsync(nativeOptions, "First_");
        lab._second = await lab.OpenAsync(nativeOptions, "Second_");

        return lab;
    }

    /// <summary>Reads the structural parents of a member key in the inventory of a store.</summary>
    internal async Task<List<string>> ReadParentsAsync(
        PrefixedStore store,
        string memberKey
    )
    {
        await using var transaction = await store.Db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            _cancellationToken);

        var parents = await store
            .Db
            .Graph<ScimMembershipGraph>()
            .InGraph(store.Inventory)
            .Structural()
            .ReachableTo(memberKey)
            .Select(node => node.Key)
            .ToListAsync(_cancellationToken);

        await transaction.CommitAsync(_cancellationToken);

        return parents;
    }

    private async Task<PrefixedStore> OpenAsync(
        DbContextOptionsBuilder nativeOptions,
        string prefix
    )
    {
        var builder = new DbContextOptionsBuilder(nativeOptions.Options).UseScimStore(prefix);
        var services = new ServiceCollection()
            .AddScimStoreServicesFromOptions(builder.Options)
            .BuildServiceProvider();

        _owned.Add(services);
        var db = new DbContext(
            builder.UseInternalServiceProvider(services)
                .Options);

        _owned.Add(db);
        await db
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(_cancellationToken);

        var store = new EfScimStore<DbContext>(db, new ScimUserNamePreparation(), TimeProvider.System, []);
        var user = await store.CreateUserAsync(s_scope, new ScimUserCreate("member"), _cancellationToken);
        var type = ScimIdentityResourceTypes.Group;
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                displayName = "team",
                members = new[] { new { value = user.Id } },
            });

        var group = await store.CreateAsync(
            s_scope,
            type,
            ScimResourceInputValidator.Parse(payload, type),
            _cancellationToken);

        var groupId = group
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The group has no id.");

        var keys = await db
            .Set<ScimResourceRecord>()
            .ToDictionaryAsync(row => row.Id, _cancellationToken);

        return new PrefixedStore(db, keys[user.Id].InventoryDigest, keys[user.Id].StorageKey, keys[groupId].StorageKey);
    }

    /// <summary>A store under one prefix with the keys of its seeded member and group.</summary>
    internal sealed record PrefixedStore(
        DbContext Db,
        string Inventory,
        string Member,
        string Group
    );
}
