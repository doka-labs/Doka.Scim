namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Queries;

/// <summary>
/// Synthetic user inventories of <see cref="Size" /> resources for the cursor scale cases, created once per shape
/// and shared by the cases of the class. Every case opens its own <see cref="CursorSession" /> on an inventory, so
/// session settings never reach another case.
/// </summary>

// WHY: xUnit creates the class fixture through reflection, which the inspection does not see.
[UsedImplicitly]
public sealed class MySqlCursorInventories : IAsyncDisposable
{
    internal const int Size = 20_000;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Task<CursorInventory>> _inventories = new(StringComparer.Ordinal);

    private readonly MySqlServer _server;

    public MySqlCursorInventories(
        MySqlServer server
    )
    {
        _server = server;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var inventory in _inventories.Values)
        {
            if (inventory.IsCompletedSuccessfully)
            {
                await inventory.Result.DisposeAsync();
            }
        }

        _gate.Dispose();
    }

    /// <summary>
    /// Returns the inventory of the shape: uuid, opaque or deep ids, or restricted for the sort case.
    /// </summary>
    internal async Task<CursorInventory> GetAsync(
        string shape,
        CancellationToken cancellationToken
    )
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_inventories.TryGetValue(shape, out var inventory))
            {
                inventory = CreateAsync(shape, cancellationToken);
                _inventories.Add(shape, inventory);
            }

            return await inventory;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CursorInventory> CreateAsync(
        string shape,
        CancellationToken cancellationToken
    )
    {
        var restricted = shape == "restricted";

        // WHY: The restricted sort case consists of plan evidence, the r_rows of ANALYZE FORMAT=JSON, a statement
        // only MariaDB has. The keyset pages are compared with an inventory sorted in memory on every target.
        var database = restricted
            ? _server.CreateMariaDbDatabase("cursor_scale")
            : _server.CreateDatabase("cursor_scale");

        await database.StartAsync(cancellationToken);
        var inventory = new CursorInventory(
            database,
            _server.Version,
            restricted
                ? "uuid"
                : shape);

        await inventory.SeedAsync(cancellationToken);
        if (restricted)
        {
            await inventory.SpreadSeedAttributesAsync(cancellationToken);
        }

        return inventory;
    }
}

/// <summary>One seeded inventory: its database, the scope of its resources and the rows sorted in memory.</summary>
internal sealed class CursorInventory : IAsyncDisposable
{
    private readonly MySqlDatabase _database;
    private readonly string _shape;
    private readonly MySqlServerVersion _version;

    internal CursorInventory(
        MySqlDatabase database,
        MySqlServerVersion version,
        string shape
    )
    {
        _database = database;
        _version = version;
        _shape = shape;
    }

    internal static ScimProvisioningScope Scope { get; } = new("synthetic-tenant", "fixture", "client");

    /// <summary>
    /// Gets the rows ordered by id with the ordinal comparer, the independent inventory of the cases.
    /// </summary>
    internal (string Id, string Name, string Sort)[] Sorted { get; private set; } = [];

    /// <summary>Gets up to four ids that share their first four characters.</summary>
    internal string[] CollidingIds => Sorted
        .GroupBy(row => row.Id[..4], StringComparer.Ordinal)
        .First(group => group.Count() >= 3)
        .Take(4)
        .Select(row => row.Id)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    internal async Task<CursorSession> OpenAsync(
        CancellationToken cancellationToken
    )
    {
        var capture = new CursorPlans();
        var db = new ScimSearchContext(Options(capture));
        var analysis = new MySqlConnection(_database.GetConnectionString());
        var session = new CursorSession(db, analysis, capture);

        // WHY: Scale reads run as long as they take; a command timeout would bound the test by wall-clock time.
        db.Database.SetCommandTimeout(0);
        await db.Database.OpenConnectionAsync(cancellationToken);
        await analysis.OpenAsync(cancellationToken);

        // WHY: The product pages must not depend on the sort length of the session, so they run with the lowest
        // value the server accepts.
        await db.Database.ExecuteSqlRawAsync("SET SESSION max_sort_length = 4", cancellationToken);
        await using var precision = new MySqlCommand("SET SESSION max_sort_length = 4", analysis);
        await precision.ExecuteNonQueryAsync(cancellationToken);

        return session;
    }

    internal async Task SeedAsync(
        CancellationToken cancellationToken
    )
    {
        await using var db = new ScimSearchContext(Options(null));
        await db.Database.EnsureCreatedAsync(cancellationToken);

        // WHY: Scale reads run as long as they take; a command timeout would bound the test by wall-clock time.
        db.Database.SetCommandTimeout(0);
        var names = new ScimUserNamePreparation();
        var store = new EfScimStore<ScimSearchContext>(db, names, TimeProvider.System, []);
        List<(string Id, string Name, string Sort)> rows = [];
        for (var first = 0; first < MySqlCursorInventories.Size; first += 200)
        {
            var batch = first;
            await store.RunMutationAsync(
                Scope,
                (session, _) =>
                {
                    for (var index = batch; index < batch + 200; index++)
                    {
                        rows.Add(AddUser(db, session, names, index));
                    }

                    return Task.FromResult(true);
                },
                null,
                cancellationToken);

            db.ChangeTracker.Clear();
        }

        await using var analysis = new MySqlConnection(_database.GetConnectionString());
        await analysis.OpenAsync(cancellationToken);
        await using var statistics = new MySqlCommand("ANALYZE TABLE Scale_ScimResources, Scale_ScimUsers", analysis);
        await statistics.ExecuteNonQueryAsync(cancellationToken);
        Sorted = rows
            .OrderBy(row => row.Id, StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>
    /// Gives the first resource two emails, one of them without a value, and copies its attribute rows to every
    /// other resource, so the sort over emails.value meets a full attribute table.
    /// </summary>
    internal async Task SpreadSeedAttributesAsync(
        CancellationToken cancellationToken
    )
    {
        await using var db = new ScimSearchContext(Options(null));

        // WHY: Scale reads run as long as they take; a command timeout would bound the test by wall-clock time.
        db.Database.SetCommandTimeout(0);
        var seed = Sorted[0];
        var type = ScimIdentityResourceTypes.User;
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                userName = seed.Name,
                emails = new object[] { new { type = "work" }, new { value = "synthetic@example.test" } },
            });

        var store = new EfScimStore<ScimSearchContext>(db, new ScimUserNamePreparation(), TimeProvider.System, []);
        await store.ReplaceAsync(
            Scope,
            type,
            seed.Id,
            ScimResourceInputValidator.Parse(payload, type),
            null,
            cancellationToken);

        var storage = ScimIdentityReservation.KeyFor(Scope.TenantId, Scope.SourceId, seed.Id);
        var columns = Assert
            .IsType<IEntityType>(db.Model.FindEntityType(typeof(ScimAttributeRecord)), exactMatch: false)
            .GetProperties()
            .Select(property => property.Name)
            .Where(name => name != nameof(ScimAttributeRecord.StorageKey))
            .ToArray();

        var nodes = await db
            .Set<ScimAttributeRecord>()
            .Where(record => record.StorageKey == storage)
            .OrderBy(record => record.NodeNumber)
            .Select(record => record.NodeNumber)
            .ToArrayAsync(cancellationToken);

        if (nodes.Length == 0)
        {
            throw new InvalidOperationException("The replaced seed resource stored no attribute rows.");
        }

        await using var analysis = new MySqlConnection(_database.GetConnectionString());
        await analysis.OpenAsync(cancellationToken);
        foreach (var node in nodes)
        {
            await CopyAttributeRowAsync(analysis, columns, storage, node, cancellationToken);
        }

        await using var stats = new MySqlCommand("ANALYZE TABLE Scale_ScimAttributeValues", analysis);
        await stats.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task CopyAttributeRowAsync(
        MySqlConnection analysis,
        string[] columns,
        string storage,
        int node,
        CancellationToken cancellationToken
    )
    {
        var names = string.Join(", ", columns.Select(name => "`" + name + "`"));
        var values = string.Join(", ", columns.Select(name => "v.`" + name + "`"));
        await using var clone = new MySqlCommand(
            $"INSERT INTO Scale_ScimAttributeValues (StorageKey, {names}) "
            + $"SELECT r.StorageKey, {values} FROM Scale_ScimResources r CROSS JOIN Scale_ScimAttributeValues v "
            + "WHERE r.StorageKey <> @seed AND v.StorageKey = @seed AND v.NodeNumber = @node",
            analysis);

        clone.Parameters.AddWithValue("@seed", storage);
        clone.Parameters.AddWithValue("@node", node);
        var copied = await clone.ExecuteNonQueryAsync(cancellationToken);
        if (copied != MySqlCursorInventories.Size - 1)
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"Attribute row {node} reached {copied} resources."));
        }
    }

    /// <summary>
    /// Returns the creation time of a row: every row has its own minute, and the minutes do not follow the ids.
    /// </summary>
    private static long CreatedTicks(
        int index
    ) => DateTime.UnixEpoch.Ticks + index * 7919L % MySqlCursorInventories.Size * TimeSpan.TicksPerMinute;

    private (string Id, string Name, string Sort) AddUser(
        ScimSearchContext db,
        ScimCreateSession session,
        ScimUserNamePreparation names,
        int index
    )
    {
        var bytes = SHA256.HashData(Encoding.ASCII.GetBytes(index.ToString(CultureInfo.InvariantCulture)));
        bytes[6] = (byte)((bytes[6] & 15) | 64);
        bytes[8] = (byte)((bytes[8] & 63) | 128);
        var prefix = _shape == "deep"
            ? new string('p', 150)
            : "customer-archive-department-north-identities";

        var id = _shape != "uuid"
            ? FormattableString.Invariant($"{prefix}-{index:D5}")
            : new Guid(bytes.AsSpan(0, 16), true).ToString("D");

        // WHY: An object id differs from its first character on. Numbered keys of one customer share their first
        // characters, so a lookup that compares only the start of the value reads all of them.
        var external = _shape == "uuid"
            ? new Guid(bytes.AsSpan(16, 16), true).ToString("D")
            : FormattableString.Invariant($"customer-{index:D5}");

        var name = FormattableString.Invariant($"person-{index:D5}");
        var created = CreatedTicks(index);
        var key = ScimIdentityReservation.KeyFor(Scope.TenantId, Scope.SourceId, id);
        ScimIdentityReservation.Stage(db, Scope.TenantId, Scope.SourceId, id);
        var resource = new ScimResourceRecord
        {
            Id = id,
            TenantId = Scope.TenantId,
            SourceId = Scope.SourceId,
            StorageKey = key,
            ResourceType = "User",
            ResourceEndpoint = "/Users",
            BaseSchemaId = ScimIdentitySchemas.User.Id,
            ExternalId = external,
            DisplayName = FormattableString.Invariant($"Person {index:D5}"),
            Revision = 1,
            CreatedUtcTicks = created,
            ModifiedUtcTicks = created + TimeSpan.TicksPerHour,
        };

        ScimIdentitySearchKeys.Apply(resource, Scope, ScimTextOrder.CodePoint);
        session.Approve(db.Add(resource));
        var comparison = names.GetComparisonKey(name);
        var user = new ScimUser
        {
            StorageKey = key,
            UserName = name,
            ComparisonKey = comparison,
            ScopedNameKey = ScimIdentityReservation.KeyFor(Scope.TenantId, Scope.SourceId, comparison),
        };

        ScimIdentitySearchKeys.Apply(user);
        session.Approve(db.Add(user));

        return (id, name, Convert.ToHexString(ScimStringComparison.GetSortKey(id, ScimTextOrder.CodePoint)));
    }

    private DbContextOptions<ScimSearchContext> Options(
        CursorPlans? capture
    )
    {
        var builder = new DbContextOptionsBuilder<ScimSearchContext>()
            .UseMySql(_database.GetConnectionString(), _version, provider => provider.UseScim())
            .UseScimStore("Scale_");

        if (capture is not null)
        {
            builder.AddInterceptors(capture);
        }

        return builder.Options;
    }
}

/// <summary>The context, analysis connection and statement capture of one case on an inventory.</summary>
internal sealed class CursorSession : IAsyncDisposable
{
    private readonly ScimSearchContext _db;

    internal CursorSession(
        ScimSearchContext db,
        MySqlConnection analysis,
        CursorPlans capture
    )
    {
        _db = db;
        Analysis = analysis;
        Capture = capture;
        Service = new EfScimIdentitySearch<ScimSearchContext>(db, new ScimUserNamePreparation());
    }

    internal MySqlConnection Analysis { get; }

    internal CursorPlans Capture { get; }

    internal EfScimIdentitySearch<ScimSearchContext> Service { get; }

    /// <summary>Gets the request of every case: users of the inventory scope, 100 per page, no total.</summary>
    internal ScimIdentitySearchRequest Baseline { get; } = new(
        CursorInventory.Scope,
        ScimIdentityResourceTypes.User,
        null,
        null,
        false,
        1,
        100,
        false,
        null,
        (_, _) => true,
        null);

    public async ValueTask DisposeAsync()
    {
        await Analysis.DisposeAsync();
        await _db.DisposeAsync();
    }

    /// <summary>Reads the exact identifiers a provisioning client looks a resource up by.</summary>
    internal async Task<(string Id, string? ExternalId, string? DisplayName)> ReadIdentifiersAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        var row = await _db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .SingleAsync(resource => resource.Id == id, cancellationToken);

        return (row.Id, row.ExternalId, row.DisplayName);
    }

    /// <summary>Reads a first page, a second one after its next position and the first again backward.</summary>
    internal async Task<(ScimIdentityPage First, ScimIdentityPage Second, ScimIdentityPage Back)>
        PageForwardAndBackAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        )
    {
        var first = await Service.SearchAsync(request, cancellationToken);
        var second = await Service.SearchAsync(request with { After = first.Next }, cancellationToken);
        var back = await Service.SearchAsync(
            request with
            {
                After = second.Previous,
                Backward = true,
            },
            cancellationToken);

        return (first, second, back);
    }
}
