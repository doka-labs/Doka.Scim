namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stages immutable released field values and their order inside the SCIM resource transaction.</summary>
[PublicAPI]
public sealed class ScimDeliveryMapping<TContext> : IScimResourceMapping<TContext>
    where TContext : DbContext
{
    private readonly ScimDeliveryProfile[] _members;

    private readonly ScimDeliveryProfile _profile;

    /// <summary>Stages immutable released field values and their order inside the SCIM resource transaction.</summary>
    public ScimDeliveryMapping(
        ScimDeliveryProfile profile,
        IEnumerable<ScimDeliveryProfile>? otherProfiles = null
    )
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profile = profile;
        _members = (otherProfiles ?? [])
            .Where(other => other.Tenant == profile.Tenant
                && other.Source == profile.Source
                && other.Target == profile.Target
                && (other.Type.BaseSchema.Id == ScimIdentitySchemas.User.Id
                    || other.Type.BaseSchema.Id == ScimIdentitySchemas.Group.Id))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <inheritdoc />
    public async Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        if (scope.TenantId != _profile.Tenant
            || scope.SourceId != _profile.Source
            || !_profile.Type.MatchesCollection(type.Name, type.Endpoint, type.BaseSchema.Id))
        {
            return;
        }

        var state = after ?? before ?? throw new InvalidOperationException("The resource transition has no state.");
        var id = state
            .Resource
            .GetProperty(ScimAttributeNames.Id)
            .GetRequiredString();

        var journal = context
            .ChangeTracker
            .Entries<ScimJournalEntry>()
            .Single(entry => entry.State == EntityState.Added
                && entry.Entity.ResourceId == id
                && entry.Entity.TenantId == scope.TenantId
                && entry.Entity.SourceId == scope.SourceId)
            .Entity;

        var payload = after is null
            ? JsonSerializer.SerializeToElement(new Dictionary<string, object>())
            : _profile.Project(after.Resource);

        var membership = await MemberDependenciesAsync(context, scope, after, cancellationToken)
            .ConfigureAwait(false);

        await ScimDeliveryRoute
            .From(_profile)
            .StageAsync(
                context,
                id,
                journal.Revision,
                journal.OperationId,
                after is null,
                null,
                payload,
                journal.ChangedUtcTicks,
                _profile.Classify(
                    before is null
                        ? default
                        : _profile.Project(before.Resource),
                    payload,
                    after is null),
                membership,
                _profile.Dependencies,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<List<ScimTargetDependency>> MemberDependenciesAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceSnapshot? after,
        CancellationToken cancellationToken
    )
    {
        if (_members.Length == 0
            || !_profile.ReleasesGroupMembers
            || after is null
            || !after.Resource.TryGetProperty(ScimAttributeNames.Members, out var members)
            || members.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var ids = members
            .EnumerateArray()
            .Where(member => member.TryGetProperty(ScimAttributeNames.Value, out var value)
                && value.ValueKind == JsonValueKind.String)
            .Select(member => member
                .GetProperty(ScimAttributeNames.Value)
                .GetRequiredString())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var keys = ids
            .Select(id => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id))
            .ToArray();

        var resources = await context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => keys.Contains(row.StorageKey))
            .Select(row => new
            {
                row.Id,
                row.ResourceType,
                row.BaseSchemaId,
                row.ResourceEndpoint,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return (from row in resources
            from mapping in _members
            where mapping.Type.MatchesCollection(row.ResourceType, row.ResourceEndpoint, row.BaseSchemaId)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            select new ScimTargetDependency(mapping.Mapping, row.ResourceType, row.Id)).ToList();
    }
}
