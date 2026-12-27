namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reads the revisions of the stored resources of one type.</summary>
internal sealed class EfScimResourceRevisionLookup<TContext> : IScimResourceRevisionLookup
    where TContext : DbContext
{
    private readonly TContext _context;

    public EfScimResourceRevisionLookup(
        TContext context
    )
    {
        _context = context;
    }

    public Task<IReadOnlyDictionary<string, long>> ListAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);

        return ScimStoreExecution.RepeatReadAsync(
            _context,
            readCancellationToken => ReadAsync(scope, type, readCancellationToken),
            cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, long>> ReadAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        var typeKey = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, type.Name);
        var rows = await _context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(resource => resource.ScopeTypeKey == typeKey)
            .Select(resource => new
            {
                resource.Id,
                resource.Revision,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.ToDictionary(row => row.Id, row => row.Revision, StringComparer.Ordinal);
    }
}
