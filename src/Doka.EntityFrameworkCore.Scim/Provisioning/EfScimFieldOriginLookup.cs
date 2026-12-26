namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reads the recorded field origins of the stored resources of one channel.</summary>
internal sealed class EfScimFieldOriginLookup<TContext> : IScimFieldOriginLookup
    where TContext : DbContext
{
    private readonly TContext _context;

    public EfScimFieldOriginLookup(
        TContext context
    )
    {
        _context = context;
    }

    public async Task<IReadOnlyList<ScimFieldOrigins>> ListAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string channelId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrEmpty(channelId);

        // WHY: The resources of one type are the indexed side; their origins are read by the start of the key.
        var typeKey = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, type.Name);
        var rows = await _context
            .Set<ScimFieldOriginRecord>()
            .AsNoTracking()
            .Where(origin => origin.ChannelId == channelId)
            .Join(
                _context
                    .Set<ScimResourceRecord>()
                    .AsNoTracking()
                    .Where(resource => resource.ScopeTypeKey == typeKey),
                origin => origin.StorageKey,
                resource => resource.StorageKey,
                (origin, resource) => new
                {
                    resource.Id,
                    origin.SchemaId,
                    origin.Field,
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(row => row.Id, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ScimFieldOrigins(
                group.Key,
                group
                    .Select(row => PatchPath(type, row.SchemaId, row.Field))
                    .Order(StringComparer.Ordinal)

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToImmutableArray()))
            .ToArray();
    }

    // WHY: The file channel removes a cleared field with the PATCH path its map writes, which names an extension
    // field by its schema URI and a base field without one.
    private static string PatchPath(
        ScimResourceTypeDefinition type,
        string schemaId,
        string field
    ) => string.Equals(schemaId, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
        ? field
        : schemaId + ":" + field;
}
