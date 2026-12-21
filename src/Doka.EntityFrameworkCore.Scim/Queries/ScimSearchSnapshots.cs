namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSearchSnapshots
{
    internal static async Task<IReadOnlyList<ScimResourceSnapshot>> ReadAsync(
        DbContext db,
        ScimIdentitySearchRequest request,
        IQueryable<ScimResourceRecord> visible,
        ScimStoredResource[] page,
        ScimDeviceCredentialStore? devices,
        CancellationToken cancellationToken
    )
    {
        if (page.Length == 0)
        {
            return [];
        }

        // WHY: Filter and sort grants apply to SQL selection. Snapshot reads also honor the requested return fields.
        if (request.IncludeInSnapshot is not null)
        {
            request = request with { CanReadField = request.CanReturnField };
        }

        var keys = page
            .Select(r => ScimIdentityReservation.KeyFor(request.Scope.TenantId, request.Scope.SourceId, r.Id))
            .ToArray();

        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var managerTarget = request.CanReadSchema?.Invoke(enterprise) == true
            ? ScimManagerDisplayReader.Target(request.Scope, request.ResourceType, request.CanReadField)
            : null;

        var permitted = ScimAttributeRepository.PermittedFields(
            request.ResourceType,
            request.CanReadSchema,
            (schema, path) => request.CanReadField(schema, path)
                || (managerTarget is not null
                    && schema == enterprise
                    && path is ScimAttributePaths.ManagerValue or ScimAttributePaths.ManagerRef));

        var query = from resource in visible
            join field in db
                .Set<ScimAttributeRecord>()
                .AsNoTracking() on resource.StorageKey equals field.StorageKey
            where keys.Contains(resource.StorageKey) && permitted.Contains(field.FieldKey)
            orderby field.StorageKey, field.NodeNumber
            select field;

        var bodies = new Dictionary<string, JsonObject>(keys.Length, StringComparer.Ordinal);
        string? currentKey = null;
        ScimAttributeRepository.BodyBuilder? builder = null;
        await foreach (var row in query
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            if (builder is null
                || currentKey != row.StorageKey)
            {
                currentKey = row.StorageKey;
                builder = new ScimAttributeRepository.BodyBuilder(request.ResourceType);
                bodies.Add(currentKey, builder.Body);
            }

            builder.Add(row);
        }

        CompleteBodies(request, keys, bodies);
        if (devices is not null)
        {
            await devices
                .ReadPageAsync(db, request, visible, page, bodies, cancellationToken)
                .ConfigureAwait(false);
        }

        await ScimMembershipSnapshotReader
            .ReadAsync(
                db,
                request.Scope,
                request.ResourceType,
                request.CanReadField,
                keys,
                bodies,
                cancellationToken)
            .ConfigureAwait(false);

        if (managerTarget is not null)
        {
            await ScimManagerDisplayReader
                .ReadPageAsync(db, request, managerTarget, bodies.Values, cancellationToken)
                .ConfigureAwait(false);
        }

        return Snapshots(request, page, keys, bodies);
    }

    /// <summary>Adds empty bodies for rows without stored values.</summary>
    private static void CompleteBodies(
        ScimIdentitySearchRequest request,
        string[] keys,
        Dictionary<string, JsonObject> bodies
    )
    {
        foreach (var key in keys)
        {
            if (!bodies.ContainsKey(key))
            {
                bodies.Add(key, ScimAttributeRepository.EmptyBody(request.ResourceType));
            }
        }
    }

    private static ScimResourceSnapshot[] Snapshots(
        ScimIdentitySearchRequest request,
        ScimStoredResource[] page,
        string[] keys,
        Dictionary<string, JsonObject> bodies
    )
    {
        var projection = new ScimResourceProjection(
            request.ResourceType,
            request
                .Scope
                .WithReadPolicy(request.CanReadField)
                .WithSchemaReadPolicy(
                    request.CanReadSchema ?? (schema => schema == request.ResourceType.BaseSchema.Id)));

        var snapshots = new ScimResourceSnapshot[page.Length];
        string? versionVariant = null;
        for (var i = 0; i < page.Length; i++)
        {
            var body = bodies[keys[i]];
            var item = page[i];
            body[ScimAttributeNames.Id] = item.Id;
            if (item.UserName is { } name)
            {
                body[ScimAttributeNames.UserName] = name;
            }

            if (item.ExternalId is { } external)
            {
                body[ScimAttributeNames.ExternalId] = external;
            }

            if (item.DisplayName is { } display)
            {
                body[ScimAttributeNames.DisplayName] = display;
            }

            if (item.Active is { } active)
            {
                body[ScimAttributeNames.Active] = active;
            }

            if (CanRead(request, ScimAttributeNames.Meta))
            {
                var meta = Meta(request, item, body, ref versionVariant);
                if (meta.Count > 0)
                {
                    body[ScimAttributeNames.Meta] = meta;
                }
            }

            var granted = projection.Apply(JsonSerializer.SerializeToElement(body));
            ScimChannelElements.Hide(request.Scope, request.ResourceType, granted);
            snapshots[i] = ScimGrantedSnapshot.WithCheckedRelationships(
                new ScimResourceSnapshot(JsonSerializer.SerializeToElement(granted), item.Revision),
                request.Scope);
        }

        return snapshots;
    }

    private static bool CanRead(
        ScimIdentitySearchRequest request,
        string path
    ) => request.CanReadField(request.ResourceType.BaseSchema.Id, path);

    private static JsonObject Meta(
        ScimIdentitySearchRequest request,
        ScimStoredResource item,
        JsonObject body,
        ref string? versionVariant
    )
    {
        var meta = new JsonObject();
        if (CanRead(request, ScimAttributePaths.MetaResourceType))
        {
            meta[ScimAttributeNames.ResourceType] = item.ResourceType;
        }

        if (CanRead(request, ScimAttributePaths.MetaVersion))
        {
            meta[ScimAttributeNames.Version] = request.VersionVariant is null
                ? "\"" + item.Revision.ToString(CultureInfo.InvariantCulture) + "\""
                : ScimResourceVersion.Tag(
                    ScimResourceVersion.WithManagerDisplay(
                        versionVariant ??= ScimSearchMetadata.RequireVersionVariant(request),
                        body),
                    ScimResourceVersion.Token(request.Scope, item.ResourceType, item.Id, item.Revision));
        }

        if (request.Scope.ServiceBase is { } serviceBase
            && CanRead(request, ScimAttributePaths.MetaLocation))
        {
            meta[ScimAttributeNames.Location] = ScimServiceBase.ResourceLocation(
                serviceBase.AbsoluteUri,
                request.ResourceType,
                item.Id);
        }

        if (CanRead(request, ScimAttributePaths.MetaCreated))
        {
            meta[ScimAttributeNames.Created] = item.Created;
        }

        if (CanRead(request, ScimAttributePaths.MetaLastModified))
        {
            meta[ScimAttributeNames.LastModified] = item.LastModified;
        }

        return meta;
    }
}
