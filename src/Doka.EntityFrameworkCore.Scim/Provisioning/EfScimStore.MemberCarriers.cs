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
                carriers[ids[row.StorageKey]] = members.ToImmutableDictionary(
                    member => member.Key,
                    member => (member.Value as JsonArray)
                        ?.Select(item => ScimJsonValues
                            .Item(item)
                            .GetValue<string>())
                        .ToImmutableArray()
                        ?? [],
                    StringComparer.Ordinal);
            }
        }

        var key = carriers.Count == 0
            ? null
            : await CarrierKeyAsync(scope, false, cancellationToken)
                .ConfigureAwait(false);

        try
        {
            return new ScimMemberCarriers(carriers, key ?? []);
        }
        finally
        {
            if (key is not null)
            {
                CryptographicOperations.ZeroMemory(key);
            }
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
        if (scope.MemberCarriers is not { Locators.Length: > 0 } write)
        {
            return false;
        }

        // WHY: A new resource has no row yet; looking it up would take a gap lock under InnoDB.
        var row = created
            ? null
            : await _context
                .Set<ScimMemberCarrierRecord>()
                .SingleOrDefaultAsync(record => record.StorageKey == storageKey, cancellationToken)
                .ConfigureAwait(false);

        var document = row is null
            ? []
            : JsonNode.Parse(row.Carriers) as JsonObject ?? [];

        if (document[write.ClientId] is not JsonObject members)
        {
            members = [];
            document[write.ClientId] = members;
        }

        var recorded = members.ToDictionary(
            member => member.Key,
            member => (member.Value as JsonArray)
                ?.Select(item => ScimJsonValues
                    .Item(item)
                    .GetValue<string>())
                .ToImmutableArray()
                ?? [],
            StringComparer.Ordinal);

        var key = await CarrierKeyAsync(scope, true, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The member carrier key could not be created.");

        ImmutableDictionary<string, ImmutableArray<string>> located;
        try
        {
            located = write.Fingerprints(desired, key, recorded);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        foreach (var (member, fingerprints) in located)
        {
            members[member] = new JsonArray(
                fingerprints
                    .Select(fingerprint => (JsonNode)fingerprint)
                    .ToArray());
        }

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

            return true;
        }

        if (row.Carriers == text)
        {
            return false;
        }

        var entry = _context.Entry(row);
        entry.Property(record => record.Carriers)
            .CurrentValue = text;

        session.Approve(entry);

        return true;
    }

    private async Task StageCarrierDeleteAsync(
        ScimCreateSession session,
        string storageKey,
        CancellationToken cancellationToken
    )
    {
        var row = await _context
            .Set<ScimMemberCarrierRecord>()
            .SingleOrDefaultAsync(record => record.StorageKey == storageKey, cancellationToken)
            .ConfigureAwait(false);

        if (row is not null)
        {
            session.Approve(_context.Remove(row));
        }
    }

    private async Task<byte[]?> CarrierKeyAsync(
        ScimProvisioningScope scope,
        bool create,
        CancellationToken cancellationToken
    )
    {
        var protection = _carrierKeys
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "Recording member carriers requires the registered index key protection.");

        var binding = new ScimIndexKeyBinding(
            "doka-scim",
            scope.TenantId,
            scope.SourceId,
            "member-carriers",
            "1",
            "carrier-fingerprint",
            "1");

        var key = await ScimIndexKeyEnvelopes
            .TryOpenAsync(_context, protection, binding, cancellationToken)
            .ConfigureAwait(false);

        return key
            ?? (create
                ? ScimIndexKeyEnvelopes.StageNewForUse(_context, protection, binding, CarrierKeyBytes)
                : null);
    }
}
