namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A candidate key layout of the store on one engine: resources with fields and group edges whose keys are numbers
/// or UUIDs; the lab seeds a group with its members and runs the reads and writes the layout must support.
/// </summary>
internal interface ICandidateLab : IAsyncDisposable
{
    /// <summary>The number of seeded member users.</summary>
    internal const int Users = 256;

    /// <summary>The context the lab works on.</summary>
    DbContext Context { get; }

    /// <summary>The table of the candidate resources.</summary>
    string Table { get; }

    /// <summary>Stores the group and its members with two fields each in one transaction.</summary>
    Task<TimeSpan> SeedAsync();

    /// <summary>The query of the first page of members with level 3, ordered by wire id.</summary>
    IQueryable<string> PageQuery();

    Task<int> CountMembersAsync();

    Task<int> CountFieldsAsync();

    Task<int> ReadGroupRevisionAsync();

    Task<int> CountResourcesAsync(
        string wireId
    );

    /// <summary>Adds an edge whose member lives in another source.</summary>
    Task<Exception?> InsertForeignMemberAsync();

    /// <summary>
    /// Deletes the edges, changes the group revision and adds a duplicate wire id in one transaction, which it rolls
    /// back after the failure.
    /// </summary>
    Task<Exception?> InsertDuplicateAndRollBackAsync();

    /// <summary>Inserts the same wire id from two contexts at once; returns whether each insert succeeded.</summary>
    Task<bool[]> RaceDuplicateInsertsAsync(
        Func<DbUpdateException, bool> isDuplicate
    );

    /// <summary>The UUID of the group and the hex digits the engine stores for its key.</summary>
    Task<(string Expected, string Stored)> ReadStoredGroupKeyAsync();

    /// <summary>Runs the whole workload, as a candidate that shares the database would have done before.</summary>
    async Task ArrangeWorkloadAsync(
        CancellationToken cancellationToken
    )
    {
        await SeedAsync();
        await PageQuery()
            .ToListAsync(cancellationToken);

        await InsertForeignMemberAsync();
        await InsertDuplicateAndRollBackAsync();
        await RaceDuplicateInsertsAsync(_ => true);
    }
}

/// <summary>Opens candidate labs for the numeric and the UUID key layout.</summary>
internal static class CandidateLab
{
    /// <summary>
    /// Opens a candidate lab; with <paramref name="ownServices" /> the candidate gets one EF service root for all
    /// its competing contexts, released with the lab.
    /// </summary>
    internal static Task<ICandidateLab> StartAsync(
        bool uuid,
        Action<DbContextOptionsBuilder> configure,
        KeyLayout layout,
        bool ownServices,
        CancellationToken cancellationToken
    ) => new Dictionary<bool, Func<Task<ICandidateLab>>>
    {
        [false] = () => CandidateLab<long>.StartAsync(() => 0L, configure, layout, ownServices, cancellationToken),
        [true] = () => CandidateLab<Guid>.StartAsync(
            Guid.CreateVersion7,
            configure,
            layout,
            ownServices,
            cancellationToken),
    }[uuid]();
}

internal sealed class CandidateLab<TKey> : ICandidateLab
    where TKey : struct
{
    // WHY: The page query reads the member through EF, which joins the required navigation the CLR type keeps
    // nullable.
    private const string MemberNavigation = nameof(CandidateMember<>.Member);

    private readonly CancellationToken _cancellationToken;
    private readonly CandidateStore<TKey> _context;
    private readonly Func<TKey> _next;
    private readonly DbContextOptions<CandidateStore<TKey>> _options;
    private readonly ServiceProvider? _services;
    private CandidateResource<TKey>? _group;

    private CandidateLab(
        ServiceProvider? services,
        DbContextOptions<CandidateStore<TKey>> options,
        KeyLayout layout,
        Func<TKey> next,
        CancellationToken cancellationToken
    )
    {
        _services = services;
        _options = options;
        _next = next;
        _cancellationToken = cancellationToken;
        _context = new CandidateStore<TKey>(options, layout);
    }

    private CandidateResource<TKey> Group => _group ?? throw new InvalidOperationException("The lab is not seeded.");

    public DbContext Context => _context;

    public string Table => CandidateStore<TKey>.Prefix + "Resources";

    public async Task<TimeSpan> SeedAsync()
    {
        _group = Row("group", "Group");
        var watch = Stopwatch.StartNew();
        await using var transaction = await _context.Database.BeginTransactionAsync(_cancellationToken);
        _context.Add(_group);
        for (var index = 0; index < ICandidateLab.Users; index++)
        {
            var member = Row(FormattableString.Invariant($"user-{index:D4}"), "User");
            member.Fields.Add(
                new CandidateField<TKey>
                {
                    Resource = member,
                    Attribute = "level",
                    Number = index % 8,
                });

            member.Fields.Add(
                new CandidateField<TKey>
                {
                    Resource = member,
                    Attribute = "score",
                    Number = index,
                    Position = 1,
                });

            _context.Add(
                new CandidateMember<TKey>
                {
                    Tenant = 1,
                    Source = 1,
                    Group = _group,
                    Member = member,
                });
        }

        await _context.SaveChangesAsync(_cancellationToken);
        await transaction.CommitAsync(_cancellationToken);
        _context.ChangeTracker.Clear();

        return watch.Elapsed;
    }

    public IQueryable<string> PageQuery()
    {
        var groupKey = Group.Key;

        return _context
            .Set<CandidateMember<TKey>>()
            .AsNoTracking()
            .Where(edge => edge.Tenant == 1
                && edge.Source == 1
                && edge.GroupKey.Equals(groupKey)
                && EF
                    .Property<CandidateResource<TKey>>(edge, MemberNavigation)
                    .Fields
                    .Any(field => field.Attribute == "level" && field.Number == 3))
            .OrderBy(edge => EF.Property<CandidateResource<TKey>>(edge, MemberNavigation)
                .WireId)
            .Select(edge => EF.Property<CandidateResource<TKey>>(edge, MemberNavigation)
                .WireId)
            .Take(4);
    }

    public Task<int> CountMembersAsync() => _context
        .Set<CandidateMember<TKey>>()
        .CountAsync(_cancellationToken);

    public Task<int> CountFieldsAsync() => _context
        .Set<CandidateField<TKey>>()
        .CountAsync(_cancellationToken);

    public Task<int> ReadGroupRevisionAsync()
    {
        var groupKey = Group.Key;

        return _context
            .Set<CandidateResource<TKey>>()
            .Where(row => row.Key.Equals(groupKey))
            .Select(row => row.Revision)
            .SingleAsync(_cancellationToken);
    }

    public Task<int> CountResourcesAsync(
        string wireId
    ) => _context
        .Set<CandidateResource<TKey>>()
        .CountAsync(row => row.WireId == wireId, _cancellationToken);

    public async Task<Exception?> InsertForeignMemberAsync()
    {
        var foreign = Row("user-0000", "User");
        foreign.Source = 2;
        _context.Add(foreign);
        await _context.SaveChangesAsync(_cancellationToken);
        _context.ChangeTracker.Clear();
        _context.Add(
            new CandidateMember<TKey>
            {
                Tenant = 1,
                Source = 1,
                GroupKey = Group.Key,
                MemberKey = foreign.Key,
            });

        var failure = await Record.ExceptionAsync(() => _context.SaveChangesAsync(_cancellationToken));
        _context.ChangeTracker.Clear();

        return failure;
    }

    public async Task<Exception?> InsertDuplicateAndRollBackAsync()
    {
        var groupKey = Group.Key;
        await using var transaction = await _context.Database.BeginTransactionAsync(_cancellationToken);
        await _context
            .Set<CandidateMember<TKey>>()
            .Where(edge => edge.GroupKey.Equals(groupKey))
            .ExecuteDeleteAsync(_cancellationToken);

        await _context
            .Set<CandidateResource<TKey>>()
            .Where(row => row.Key.Equals(groupKey))
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, 2), _cancellationToken);

        _context.Add(Row("user-0000", "User"));
        var failure = await Record.ExceptionAsync(() => _context.SaveChangesAsync(_cancellationToken));
        await transaction.RollbackAsync(_cancellationToken);
        _context.ChangeTracker.Clear();

        return failure;
    }

    public async Task<bool[]> RaceDuplicateInsertsAsync(
        Func<DbUpdateException, bool> isDuplicate
    )
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = 0;

        return await Task.WhenAll(
            Task.Run(TryInsertAsync, _cancellationToken),
            Task.Run(TryInsertAsync, _cancellationToken));

        async Task<bool> TryInsertAsync()
        {
            await using var contender = new CandidateStore<TKey>(_options, _context.Layout);
            await contender.Database.OpenConnectionAsync(_cancellationToken);
            contender.Add(Row("contended-id", "User"));
            if (Interlocked.Increment(ref ready) == 2)
            {
                gate.SetResult();
            }

            await gate.Task.WaitAsync(_cancellationToken);
            await using var transaction = await contender.Database.BeginTransactionAsync(_cancellationToken);
            try
            {
                await contender.SaveChangesAsync(_cancellationToken);
                await transaction.CommitAsync(_cancellationToken);

                return true;
            }
            catch (DbUpdateException error) when (isDuplicate(error))
            {
                return false;
            }
        }
    }

    public async Task<(string Expected, string Stored)> ReadStoredGroupKeyAsync()
    {
        var key = await _context
            .Set<CandidateResource<TKey>>()
            .Where(row => row.WireId == "group")
            .Select(row => row.Key)
            .SingleAsync(_cancellationToken);

        if (key is not Guid uuid)
        {
            throw new InvalidOperationException("Only a UUID key is stored as bytes.");
        }

        await using var command = _context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $"SELECT HEX(`Key`) FROM `{Table}` WHERE WireId = 'group'";
        var stored = await command.ExecuteScalarAsync(_cancellationToken) as string
            ?? throw new InvalidOperationException("The group key was not read.");

        return (uuid.ToString("N", CultureInfo.InvariantCulture), stored);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }
    }

    internal static async Task<ICandidateLab> StartAsync(
        Func<TKey> next,
        Action<DbContextOptionsBuilder> configure,
        KeyLayout layout,
        bool ownServices,
        CancellationToken cancellationToken
    )
    {
        var builder = new DbContextOptionsBuilder<CandidateStore<TKey>>();
        configure(builder);
        ServiceProvider? services = null;
        if (ownServices)
        {
            var collection = new ServiceCollection();
            foreach (var extension in builder.Options.Extensions)
            {
                extension.ApplyServices(collection);
            }

            services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            builder.UseInternalServiceProvider(services);
        }

        var lab = new CandidateLab<TKey>(services, builder.Options, layout, next, cancellationToken);
        await lab._context.Database.OpenConnectionAsync(cancellationToken);
        await lab
            ._context
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        return lab;
    }

    private CandidateResource<TKey> Row(
        string id,
        string kind
    ) => new()
    {
        Tenant = 1,
        Source = 1,
        WireId = id,
        Kind = kind,
        Revision = 1,
        Key = _next(),
    };
}
