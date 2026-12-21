namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimManagerDisplayReader
{
    internal static ScimResourceTypeDefinition? Target(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        Func<string, string, bool> canReadField
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

        return scope.ManagerDisplayAccess is not null
            && type.BaseSchema.Id == ScimIdentitySchemas.User.Id
            && type.Extensions.Any(extension => extension.Schema.Id == enterprise)
            && canReadField(enterprise, ScimAttributeNames.Manager)
            && canReadField(enterprise, ScimAttributePaths.ManagerDisplayName)
                ? scope.MembershipTypes.FirstOrDefault(candidate
                    => candidate.Name == ScimResourceTypeNames.User
                    && candidate.BaseSchema.Id == ScimIdentitySchemas.User.Id)
                : null;
    }

    internal static async Task<string?> ReadNameAsync(
        DbContext db,
        string tenant,
        string source,
        ScimResourceTypeDefinition user,
        string id,
        CancellationToken cancellationToken
    )
    {
        db
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        var key = ScimIdentityReservation.KeyFor(tenant, source, id);
        var target = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == key)
            .Select(row => new
            {
                row.Id,
                row.TenantId,
                row.SourceId,
                row.ResourceType,
                row.BaseSchemaId,
                row.ResourceEndpoint,
                row.DisplayName,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (target is null
            || target.Id != id
            || target.TenantId != tenant
            || target.SourceId != source
            || target.ResourceType != user.Name
            || target.BaseSchemaId != user.BaseSchema.Id)
        {
            return null;
        }

        if (target.ResourceEndpoint != user.Endpoint)
        {
            throw ScimReferenceSource.EndpointMismatch();
        }

        return target.DisplayName;
    }

    internal static async Task ReadPageAsync(
        DbContext db,
        ScimIdentitySearchRequest request,
        ScimResourceTypeDefinition user,
        IEnumerable<JsonObject> bodies,
        CancellationToken cancellationToken
    )
    {
        var scope = request.Scope;
        var authorize = scope.ManagerDisplayAccess
            ?? throw new InvalidOperationException("Manager display reads run only with a configured access check.");

        var references = ScimTypedScalarPredicate.References(
            scope.ServiceBase,
            request.ResourceType,
            scope.EffectiveReferenceTypes);

        var managers = Managers(bodies, references, user);
        var keys = new List<string>(managers.Count);
        foreach (var id in managers.Keys)
        {
            if (await authorize(user, id, cancellationToken)
                .ConfigureAwait(false))
            {
                keys.Add(ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id));
            }
        }

        if (keys.Count == 0)
        {
            return;
        }

        var rows = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => keys.Contains(row.StorageKey)
                && row.TenantId == scope.TenantId
                && row.SourceId == scope.SourceId
                && row.ResourceType == user.Name
                && row.BaseSchemaId == user.BaseSchema.Id)
            .Select(row => new
            {
                row.Id,
                row.TenantId,
                row.SourceId,
                row.ResourceType,
                row.BaseSchemaId,
                row.ResourceEndpoint,
                row.DisplayName,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in rows)
        {
            if (row.TenantId != scope.TenantId
                || row.SourceId != scope.SourceId
                || row.ResourceType != user.Name
                || row.BaseSchemaId != user.BaseSchema.Id
                || !managers.TryGetValue(row.Id, out var sources))
            {
                continue;
            }

            if (row.ResourceEndpoint != user.Endpoint)
            {
                throw ScimReferenceSource.EndpointMismatch();
            }

            if (string.IsNullOrEmpty(row.DisplayName)
                || !await authorize(user, row.Id, cancellationToken)
                    .ConfigureAwait(false))
            {
                continue;
            }

            foreach (var manager in sources)
            {
                manager[ScimAttributeNames.DisplayName] = row.DisplayName;
            }
        }
    }

    /// <summary>Groups the manager objects of the page bodies by the local id they reference.</summary>
    private static Dictionary<string, List<JsonObject>> Managers(
        IEnumerable<JsonObject> bodies,
        ScimReferenceComparison references,
        ScimResourceTypeDefinition user
    )
    {
        var managers = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        foreach (var body in bodies)
        {
            if (body[ScimIdentitySchemas.EnterpriseUser.Id]?[ScimAttributeNames.Manager] is not JsonObject manager)
            {
                continue;
            }

            var id = (string?)manager[ScimAttributeNames.Value];
            if (id is null
                && (string?)manager[ScimAttributeNames.Ref] is { } reference)
            {
                id = references.GetLocalResourceId(reference, user.Name);
            }

            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            if (!managers.TryGetValue(id, out var sources))
            {
                managers.Add(id, sources = []);
            }

            sources.Add(manager);
        }

        return managers;
    }
}
