namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimCreateTypeBindings
{
    private readonly ScimResourceTypeDefinition[] _types;

    private readonly Dictionary<string, string> _witnesses = new(StringComparer.Ordinal);

    public ScimCreateTypeBindings(
        IEnumerable<ScimResourceTypeDefinition> types
    )
    {
        _types = types
            .DistinctBy(type => type.Name, StringComparer.Ordinal)
            .OrderBy(type => type.Name, StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    internal bool NeedsBootstrap => _witnesses.Count < _types.Length;
    internal bool HasWitnesses => _witnesses.Count > 0;

    internal async Task FindWitnessesAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var rows = db.Set<ScimResourceRecord>();
        foreach (var type in _types)
        {
            var typeKey = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, type.Name);
            var endpointKey = ScimIdentityReservation.KeyFor(type.Name, type.BaseSchema.Id, type.Endpoint);

            // WHY: One consistent read excludes a type whose rows are bound to more than one endpoint without taking a
            // serializable next-key lock on the absent endpoint. The two comparisons seek the index on type and
            // endpoint, where an inequality would read every resource of the type.
            var witness = await rows
                .Where(row => row.ScopeTypeKey == typeKey
                    && row.EndpointKey == endpointKey
                    && !rows.Any(other => other.ScopeTypeKey == typeKey && other.EndpointKey.CompareTo(endpointKey) < 0)
                    && !rows.Any(other => other.ScopeTypeKey == typeKey
                        && other.EndpointKey.CompareTo(endpointKey) > 0))
                .Select(row => row.StorageKey)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (witness is not null)
            {
                _witnesses.Add(type.Name, witness);
            }
        }
    }

    internal async Task<bool> PinWitnessesAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        foreach (var type in _types)
        {
            if (!_witnesses.TryGetValue(type.Name, out var key))
            {
                continue;
            }

            // WHY: The writer skips the endpoint check of the type on the strength of its witness. A shared lock keeps
            // the witness until the writer commits, so the last row of the type cannot be deleted and the type
            // remounted at another endpoint in between.
            var row = await ScimRowLocking
                .Shared(
                    db,
                    db
                        .Set<ScimResourceRecord>()
                        .Where(record => record.StorageKey == key))
                .Select(record => new
                {
                    record.TenantId,
                    record.SourceId,
                    record.ResourceType,
                    record.BaseSchemaId,
                    record.ResourceEndpoint,
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (row is null
                || row.TenantId != scope.TenantId
                || row.SourceId != scope.SourceId
                || row.ResourceType != type.Name
                || row.BaseSchemaId != type.BaseSchema.Id
                || row.ResourceEndpoint != type.Endpoint)
            {
                _witnesses.Clear();
                return false;
            }
        }

        return true;
    }

    internal Task EnsureTypeAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    ) => _witnesses.ContainsKey(type.Name)
        ? Task.CompletedTask
        : ScimReferenceSource.EnsureTypeAsync(db, scope, type, cancellationToken);
}
