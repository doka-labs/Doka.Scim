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

    public Task<IReadOnlyList<ScimFieldOrigins>> ListAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string channelId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrEmpty(channelId);

        return ScimStoreExecution.RepeatReadAsync(
            _context,
            readCancellationToken => ReadAsync(scope, type, channelId, readCancellationToken),
            cancellationToken);
    }

    private async Task<IReadOnlyList<ScimFieldOrigins>> ReadAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string channelId,
        CancellationToken cancellationToken
    )
    {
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

        var members = await MembersAsync(type, typeKey, channelId, cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(row => (row.Id, Field: new ScimChannelField(row.SchemaId, row.Field)))
            .Where(row => members is null
                || ScimChannelElements.AttributePath(row.Field.Path) != ScimAttributeNames.Members
                || members.Contains((row.Id, row.Field.Path)))
            .GroupBy(row => row.Id, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ScimFieldOrigins(
                group.Key,
                group
                    .Select(row => row.Field)
                    .OrderBy(field => field.SchemaId, StringComparer.Ordinal)
                    .ThenBy(field => field.Path, StringComparer.Ordinal)

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToImmutableArray()))
            .ToArray();
    }

    /// <summary>
    ///     Lists the member fields that still hold a member, by Group id and field path, or null for another type.
    /// </summary>
    /// <remarks>
    ///     WHY: Deleting a resource takes it out of its Groups without a write of the Group, so the origin of a member
    ///     field can outlive its last member. Such a field has no value to clear and is no carrier.
    /// </remarks>
    private async Task<HashSet<(string Id, string Path)>?> MembersAsync(
        ScimResourceTypeDefinition type,
        string typeKey,
        string channelId,
        CancellationToken cancellationToken
    )
    {
        if (type.BaseSchema.Id != ScimIdentitySchemas.Group.Id
            || !type.BaseSchema.TryGetAttribute(ScimAttributeNames.Members, out var attribute))
        {
            return null;
        }

        var resources = _context
            .Set<ScimResourceRecord>()
            .AsNoTracking();

        var held = await _context
            .Set<ScimGroupMemberRecord>()
            .AsNoTracking()
            .Join(
                resources.Where(resource => resource.ScopeTypeKey == typeKey
                    && _context
                        .Set<ScimFieldOriginRecord>()
                        .Any(origin => origin.StorageKey == resource.StorageKey && origin.ChannelId == channelId)),
                member => member.GroupKey,
                resource => resource.StorageKey,
                (member, resource) => new
                {
                    resource.Id,
                    member.MemberKey,
                    member.Type,
                })
            .Join(
                resources,
                member => member.MemberKey,
                resource => resource.StorageKey,
                (member, resource) => new
                {
                    member.Id,
                    Type = member.Type ?? resource.ResourceType,
                })
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return held
            .Select(member => (member.Id,
                ScimChannelElements.FieldPath(attribute, ScimChannelElements.Key(attribute, member.Type))))
            .ToHashSet();
    }
}
