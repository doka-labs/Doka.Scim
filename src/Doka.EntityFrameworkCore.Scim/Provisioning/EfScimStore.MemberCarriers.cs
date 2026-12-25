namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext> : IScimMemberCarrierStore
{
    private const int CarrierKeyBytes = 32;

    private IScimIndexKeyProtection? _carrierKeys;

    /// <inheritdoc />
    public async Task<ScimMemberCarriers> ReadCarriersAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string clientId,
        IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(resourceIds);
        var ids = resourceIds
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(
                id => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id),
                id => id,
                StringComparer.Ordinal);

        var storageKeys = ids.Keys.ToArray();

        // WHY: A completion that a write produces in its own transaction reads the carriers that write staged.
        var staged = _context
            .Set<ScimMemberCarrierRecord>()
            .Local
            .Where(row => ids.ContainsKey(row.StorageKey))
            .ToArray();

        var rows = (await _context
                .Set<ScimMemberCarrierRecord>()
                .AsNoTracking()
                .Where(row => storageKeys.Contains(row.StorageKey))
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false))
            .Where(row => staged.All(local => local.StorageKey != row.StorageKey))
            .Concat(staged)
            .ToArray();

        var carriers =
            new Dictionary<string, ImmutableDictionary<string, ImmutableArray<string>>>(StringComparer.Ordinal);

        foreach (var row in rows)
        {
            if (JsonNode.Parse(row.Carriers) is JsonObject document
                && document[clientId] is JsonObject members)
            {
                carriers[ids[row.StorageKey]] = Recorded(members);
            }
        }

        if (carriers.Count == 0)
        {
            return new ScimMemberCarriers(carriers, []);
        }

        var key = await ScimIndexKeyEnvelopes
                .TryOpenAsync(_context, CarrierProtection(), CarrierKeyBinding(scope), cancellationToken)
                .ConfigureAwait(false)
            ?? throw ScimIndexKeyEnvelopes.Missing();

        try
        {
            return new ScimMemberCarriers(carriers, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    ///     Records the carriers a write located in the resource it produces, and returns whether they changed.
    /// </summary>
    private async Task<bool> StageCarriersAsync(
        ScimProvisioningScope scope,
        ScimCreateSession session,
        string storageKey,
        JsonObject desired,
        bool created,
        CancellationToken cancellationToken
    )
    {
        if (scope.MemberCarriers is not { } write
            || (created && write.Locators.Length == 0))
        {
            return false;
        }

        // WHY: A new resource has no row yet; looking it up would take a gap lock under InnoDB.
        var row = created
            ? null
            : await _context
                .Set<ScimMemberCarrierRecord>()
                .AsTracking()
                .SingleOrDefaultAsync(record => record.StorageKey == storageKey, cancellationToken)
                .ConfigureAwait(false);

        var document = row is null
            ? []
            : JsonNode.Parse(row.Carriers) as JsonObject ?? [];

        var recorded = Recorded(document[write.ClientId] as JsonObject ?? []);

        // WHY: The agreement no longer names these members, so nothing would ever read or replace their carriers. No
        // response shows them, so removing them alone is no change of the resource.
        var current = recorded.RemoveRange(recorded.Keys.Except(write.Members, StringComparer.Ordinal));
        var located = write.Locators.Length == 0
            ? []
            : await LocateAsync(scope, write, desired, recorded, cancellationToken)
                .ConfigureAwait(false);

        var moved = located.Any(member => !recorded.TryGetValue(member.Key, out var before)
            || !before.SequenceEqual(member.Value, StringComparer.Ordinal));

        if (!moved
            && current.Count == recorded.Count)
        {
            return false;
        }

        document[write.ClientId] = new JsonObject(
            current
                .SetItems(located)
                .OrderBy(member => member.Key, StringComparer.Ordinal)
                .Select(member => KeyValuePair.Create(
                    member.Key,
                    (JsonNode?)new JsonArray(
                        member
                            .Value
                            .Select(fingerprint => (JsonNode)fingerprint)
                            .ToArray()))));

        var text = document.ToJsonString();
        if (row is null)
        {
            session.Approve(
                _context.Add(
                    new ScimMemberCarrierRecord
                    {
                        StorageKey = storageKey,
                        Carriers = text,
                    }));

            return moved;
        }

        var entry = _context.Entry(row);
        entry.Property(record => record.Carriers)
            .CurrentValue = text;

        session.Approve(entry);

        return moved;
    }

    private async Task<ImmutableDictionary<string, ImmutableArray<string>>> LocateAsync(
        ScimProvisioningScope scope,
        ScimMemberCarrierWrite write,
        JsonObject desired,
        ImmutableDictionary<string, ImmutableArray<string>> recorded,
        CancellationToken cancellationToken
    )
    {
        var key = await ScimIndexKeyEnvelopes
            .OpenOrStageAsync(
                _context,
                CarrierProtection(),
                CarrierKeyBinding(scope),
                CarrierKeyBytes,
                RecordedCarriers(scope),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return write.Fingerprints(desired, key, recorded);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static ImmutableDictionary<string, ImmutableArray<string>> Recorded(
        JsonObject members
    ) => members.ToImmutableDictionary(
        member => member.Key,
        member => (member.Value as JsonArray)
            ?.Select(item => ScimJsonValues
                .Item(item)
                .GetValue<string>())
            .ToImmutableArray()
            ?? [],
        StringComparer.Ordinal);

    private async Task StageCarrierDeleteAsync(
        ScimCreateSession session,
        string storageKey,
        CancellationToken cancellationToken
    )
    {
        var row = await _context
            .Set<ScimMemberCarrierRecord>()
            .AsTracking()
            .SingleOrDefaultAsync(record => record.StorageKey == storageKey, cancellationToken)
            .ConfigureAwait(false);

        if (row is not null)
        {
            session.Approve(_context.Remove(row));
        }
    }

    /// <summary>Selects the carriers of the tenant and source, which only their recorded key can compare.</summary>
    private IQueryable<ScimMemberCarrierRecord> RecordedCarriers(
        ScimProvisioningScope scope
    ) => _context
        .Set<ScimMemberCarrierRecord>()
        .AsNoTracking()
        .Where(record => _context
            .Set<ScimResourceRecord>()
            .Any(resource => resource.StorageKey == record.StorageKey
                && resource.TenantId == scope.TenantId
                && resource.SourceId == scope.SourceId));

    private IScimIndexKeyProtection CarrierProtection() => _carrierKeys
        ?? throw new ScimProtocolException(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "Recording member carriers requires the registered index key protection.");

    private static ScimIndexKeyBinding CarrierKeyBinding(
        ScimProvisioningScope scope
    ) => new(
        "doka-scim",
        scope.TenantId,
        scope.SourceId,
        "member-carriers",
        "1",
        "carrier-fingerprint",
        "1");
}
