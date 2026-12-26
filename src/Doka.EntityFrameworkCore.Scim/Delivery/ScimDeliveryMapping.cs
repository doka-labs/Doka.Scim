namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stages immutable released field values and their order inside the SCIM resource transaction.</summary>
[PublicAPI]
public sealed class ScimDeliveryMapping<TContext> : IScimResourceMapping<TContext>
    where TContext : DbContext
{
    private readonly ScimDeliveryProfile[] _members;

    private readonly ScimDeliveryProfile _profile;

    /// <summary>Creates the mapping for one delivery profile.</summary>
    /// <param name="profile">The inventory, collection, target and fields that the mapping releases.</param>
    /// <param name="otherProfiles">
    ///     Further profiles of the host. Those of the same target can deliver members that this one references.
    ///     Without them the mapping knows no other member profile.
    /// </param>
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
        ScimResourceChange change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(change);
        var type = change.Type;
        if (scope.TenantId != _profile.Tenant
            || scope.SourceId != _profile.Source
            || !_profile.Type.MatchesCollection(type.Name, type.Endpoint, type.BaseSchema.Id))
        {
            return;
        }

        var deleted = change.After is null;
        var previous = change.Before is null
            ? default
            : _profile.Project(change.Before.Resource);

        var payload = change.After is null
            ? JsonSerializer.SerializeToElement(new Dictionary<string, object>())
            : _profile.Project(change.After.Resource);

        var membership = await MemberDependenciesAsync(context, scope, change.After, cancellationToken)
            .ConfigureAwait(false);

        await ScimDeliveryRoute
            .From(_profile)
            .StageAsync(
                context,
                change.ResourceId,
                change.Revision,
                change.OperationId,
                deleted,
                new ScimDeliveryCause(change.Operation, change.PreviousRevision, ChangedFields(previous, payload)),
                null,
                payload,
                change.Changed.UtcTicks,
                _profile.Classify(previous, payload, deleted),
                membership,
                _profile.Dependencies,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Names the released fields whose value differs. Only released fields are compared, so the message does not
    ///     tell its recipient that another attribute changed.
    /// </summary>
    private static string ChangedFields(
        JsonElement previous,
        JsonElement current
    )
    {
        var before = Members(previous);
        var after = Members(current);

        return string.Join(
            ' ',
            before
                .Keys
                .Union(after.Keys, StringComparer.Ordinal)
                .Where(name => !before.TryGetValue(name, out var left)
                    || !after.TryGetValue(name, out var right)
                    || !JsonElement.DeepEquals(left, right))
                .Order(StringComparer.Ordinal));

        static Dictionary<string, JsonElement> Members(
            JsonElement value
        ) => value.ValueKind != JsonValueKind.Object
            ? []
            : value
                .EnumerateObject()
                .ToDictionary(field => field.Name, field => field.Value, StringComparer.Ordinal);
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
