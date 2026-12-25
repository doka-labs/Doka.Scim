namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class EfScimJournal<TContext> : IScimJournal, IScimJournalMaintenance
    where TContext : DbContext
{
    private const int MaximumBatch = 1000;
    private readonly TimeProvider _clock;
    private readonly TContext _db;
    private readonly ScimJournalPolicy _policy;
    private readonly EfScimStore<TContext> _store;

    public EfScimJournal(
        TContext db,
        EfScimStore<TContext> store,
        ScimJournalPolicy policy,
        TimeProvider clock
    )
    {
        _db = db;
        _store = store;
        _policy = policy;
        _clock = clock;
    }

    public async Task<ScimJournalPage> ReadAsync(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        long afterRevision,
        int count,
        DateTimeOffset? from,
        DateTimeOffset? until,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, ScimJournalAction.ReadHistory, resourceType, resourceId);
        ArgumentOutOfRangeException.ThrowIfNegative(afterRevision);
        CheckBatch(count);
        if (from > until)
        {
            throw new ArgumentException("The journal time interval is reversed.", nameof(until));
        }

        var entries = HistoryEntries(scope, resourceType, resourceId, afterRevision, from, until);
        var page = await entries
            .AsNoTracking()
            .OrderBy(row => row.Revision)
            .Take(count + 1)
            .Select(row => new JournalRow
            {
                TenantId = row.TenantId,
                SourceId = row.SourceId,
                ResourceType = row.ResourceType,
                ResourceId = row.ResourceId,
                ActorId = row.ActorId,
                Operation = row.Operation,
                OperationId = row.OperationId,
                RunId = row.RunId,
                RunPosition = row.RunPosition,
                PreviousRevision = row.PreviousRevision,
                Revision = row.Revision,
                ChangedUtcTicks = row.ChangedUtcTicks,
                FormatVersion = row.FormatVersion,
                SchemaId = row.SchemaId,
                ChangedAttributes = row.ChangedAttributes,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Demand(scope, ScimJournalAction.ReadHistory, resourceType, resourceId);
        var selected = SelectReadable(page, count, scope, resourceType, resourceId);
        var valueRevisions = selected
            .Where(item => item.ValuePaths.Count > 0)
            .Select(item => item.Row.Revision)
            .ToArray();

        Dictionary<long, string> captured = [];
        if (valueRevisions.Length > 0)
        {
            Demand(scope, ScimJournalAction.ReadHistory, resourceType, resourceId);
            captured = await entries
                .Where(row => valueRevisions.Contains(row.Revision) && row.ReleasedValues != null)
                .Select(row => new
                {
                    row.Revision,
                    Values = EF.Property<string>(row, nameof(ScimJournalEntry.ReleasedValues)),
                })
                .ToDictionaryAsync(row => row.Revision, row => row.Values, cancellationToken)
                .ConfigureAwait(false);
        }

        Dictionary<long, string> links = [];
        if (selected.Length > 0
            && _policy.ReadMappings(scope, resourceType, resourceId))
        {
            Demand(scope, ScimJournalAction.ReadHistory, resourceType, resourceId);
            var revisions = selected
                .Select(item => item.Row.Revision)
                .ToArray();

            links = await entries
                .Where(row => revisions.Contains(row.Revision) && row.MappingLinks != null)
                .Select(row => new
                {
                    row.Revision,
                    Links = EF.Property<string>(row, nameof(ScimJournalEntry.MappingLinks)),
                })
                .ToDictionaryAsync(row => row.Revision, row => row.Links, cancellationToken)
                .ConfigureAwait(false);
        }

        Demand(scope, ScimJournalAction.ReadHistory, resourceType, resourceId);
        var history = selected
            .Select(item => Revision(item, captured, links, scope, resourceType, resourceId))
            .ToArray();

        Demand(scope, ScimJournalAction.ReadHistory, resourceType, resourceId);

        return new ScimJournalPage(history, page.Count > count);
    }

    private IQueryable<ScimJournalEntry> HistoryEntries(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        long afterRevision,
        DateTimeOffset? from,
        DateTimeOffset? until
    )
    {
        var entries = Resource(scope, resourceType, resourceId)
            .Where(row => row.Revision > afterRevision);

        if (from is { } start)
        {
            entries = entries.Where(row => row.ChangedUtcTicks >= start.UtcTicks);
        }

        if (until is { } end)
        {
            entries = entries.Where(row => row.ChangedUtcTicks < end.UtcTicks);
        }

        return entries;
    }

    /// <summary>Checks the scope of every returned row and keeps the paths and values the policy releases.</summary>
    private JournalSelection[] SelectReadable(
        List<JournalRow> page,
        int count,
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId
    ) => page
        .Take(count)
        .Select(row =>
        {
            if (row.TenantId != scope.TenantId
                || row.SourceId != scope.SourceId
                || row.ResourceId != resourceId
                || row.ResourceType != resourceType)
            {
                throw new InvalidOperationException("The stored journal scope is inconsistent.");
            }

            var paths = _store
                .JournalProtection
                .Open(
                    row.SchemaId,
                    row.TenantId,
                    row.SourceId,
                    row.ResourceId,
                    row.Revision,
                    ScimJournalProtection.Paths,
                    row.ChangedAttributes)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(path => _policy.ReadPath(scope, resourceType, resourceId, path))
                .ToArray();

            var valuePaths = paths
                .Where(path => _policy.ReadValue(scope, resourceType, resourceId, path))
                .ToHashSet(StringComparer.Ordinal);

            return new JournalSelection(row, paths, valuePaths);
        })

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Builds one released revision, rechecking every path, value and mapping against the policy.</summary>
    private ScimJournalRevision Revision(
        JournalSelection item,
        Dictionary<long, string> captured,
        Dictionary<long, string> links,
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId
    )
    {
        var row = item.Row;
        var paths = item
            .Paths
            .Where(path => _policy.ReadPath(scope, resourceType, resourceId, path))
            .ToArray();

        var values = new Dictionary<string, ScimJournalValues>(StringComparer.Ordinal);
        if (captured.TryGetValue(row.Revision, out var json))
        {
            if (row.FormatVersion != 1)
            {
                throw new InvalidOperationException("Unsupported journal format version.");
            }

            item.ValuePaths.IntersectWith(paths);
            using var document = JsonDocument.Parse(
                _store.JournalProtection.Open(
                    row.SchemaId,
                    row.TenantId,
                    row.SourceId,
                    row.ResourceId,
                    row.Revision,
                    ScimJournalProtection.Values,
                    json));

            foreach (var field in document.RootElement.EnumerateObject())
            {
                if (item.ValuePaths.Contains(field.Name)
                    && _policy.ReadValue(scope, resourceType, resourceId, field.Name))
                {
                    values.Add(field.Name, ScimJsonValues.Required<ScimJournalValues>(field.Value));
                }
            }
        }

        var mappings = links.TryGetValue(row.Revision, out var released)
            && _policy.ReadMappings(scope, resourceType, resourceId)
                ? ScimJsonValues.Required<ScimJournalMappingLink[]>(released)
                : [];

        return new ScimJournalRevision(
            row.ResourceId,
            row.ResourceType,
            row.SourceId,
            row.ActorId,
            row.Operation,
            row.OperationId,
            row.PreviousRevision,
            row.Revision,
            new DateTimeOffset(row.ChangedUtcTicks, TimeSpan.Zero),
            row.FormatVersion,
            row.SchemaId,
            paths,
            values,
            mappings)
        {
            RunId = row.RunId,
            RunPosition = row.RunPosition,
        };
    }

    private IQueryable<ScimJournalEntry> Resource(
        ScimProvisioningScope scope,
        string type,
        string id
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        ArgumentException.ThrowIfNullOrEmpty(id);
        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);
        var collation = ScimSqlCollation.Ordinal(_db.Database.ProviderName);
        var exactType = type + "|";

        return _db
            .Set<ScimJournalEntry>()
            .Where(row => row.StorageKey == key
                && EF.Functions.Collate(row.ResourceType + "|", collation) == exactType
                && row.ResourceId == id
                && row.TenantId == scope.TenantId
                && row.SourceId == scope.SourceId);
    }

    private void Demand(
        ScimProvisioningScope scope,
        ScimJournalAction action,
        string? type,
        string? id
    )
    {
        if (!_policy.Allows(scope, action, type, id))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Journal access denied.");
        }
    }

    private static void CheckBatch(
        int count
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MaximumBatch);
    }

    private sealed class JournalRow
    {
        public string TenantId { get; init; } = string.Empty;
        public string SourceId { get; init; } = string.Empty;
        public string ResourceType { get; init; } = string.Empty;
        public string ResourceId { get; init; } = string.Empty;
        public string ActorId { get; init; } = string.Empty;
        public string Operation { get; init; } = string.Empty;
        public string OperationId { get; init; } = string.Empty;
        public string? RunId { get; init; }
        public long? RunPosition { get; init; }
        public long? PreviousRevision { get; init; }
        public long Revision { get; init; }
        public long ChangedUtcTicks { get; init; }
        public int FormatVersion { get; init; }
        public string SchemaId { get; init; } = string.Empty;
        public string ChangedAttributes { get; init; } = string.Empty;
    }

    private sealed record JournalSelection(
        JournalRow Row,
        string[] Paths,
        HashSet<string> ValuePaths
    );
}
