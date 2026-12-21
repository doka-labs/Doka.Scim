namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    private async Task ReadCustomAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        JsonObject body,
        bool forMutation,
        CancellationToken cancellationToken
    )
    {
        if (!HasCustomFields(type)
            || (!forMutation && _customDisclosure is null))
        {
            return;
        }

        if (resource.TenantId != scope.TenantId
            || resource.SourceId != scope.SourceId
            || resource.BaseSchemaId != type.BaseSchema.Id)
        {
            throw ConfigurationFailure();
        }

        var allowed = CustomFields(type, body)
            .Values
            .Where(f => forMutation || MayReadCustom(scope, resource.Id, f, null))
            .ToDictionary(
                f => ScimIdentityReservation.KeyFor(resource.StorageKey, f.Storage.SchemaId, f.Storage.Name),
                StringComparer.Ordinal);

        if (allowed.Count == 0)
        {
            return;
        }

        var keys = allowed.Keys.ToArray();
        var rows = await db
            .Set<ScimDeviceCredentialRecord>()
            .AsNoTracking()
            .Where(row => row.Returnable && row.StorageKey == resource.StorageKey && keys.Contains(row.CredentialKey))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in rows)
        {
            ReadRow(scope, resource, row, allowed[row.CredentialKey], forMutation, null);
        }
    }

    private async Task ReadCustomPageAsync(
        DbContext db,
        ScimIdentitySearchRequest request,
        IQueryable<ScimResourceRecord> visible,
        ScimStoredResource[] page,
        Dictionary<string, JsonObject> bodies,
        CancellationToken cancellationToken
    )
    {
        if (!HasCustomFields(request.ResourceType)
            || _customDisclosure is null)
        {
            return;
        }

        var allowed = new Dictionary<string, CustomField>(StringComparer.Ordinal);
        foreach (var item in page)
        {
            var key = ScimIdentityReservation.KeyFor(request.Scope.TenantId, request.Scope.SourceId, item.Id);
            foreach (var field in CustomFields(request.ResourceType, bodies[key])
                .Values)
            {
                if (!(request.CanReadSchema?.Invoke(field.Schema.Id) ?? field.Schema == request.ResourceType.BaseSchema)
                    || !MayReadCustom(request.Scope, item.Id, field, request.CanReadField))
                {
                    continue;
                }

                allowed.Add(ScimIdentityReservation.KeyFor(key, field.Storage.SchemaId, field.Storage.Name), field);
            }
        }

        if (allowed.Count == 0)
        {
            return;
        }

        var keys = allowed.Keys.ToArray();
        var query = from resource in visible
            join credential in db
                .Set<ScimDeviceCredentialRecord>()
                .AsNoTracking() on resource.StorageKey equals credential.StorageKey
            where credential.Returnable && keys.Contains(credential.CredentialKey)
            select new
            {
                Resource = resource,
                Credential = credential,
            };

        foreach (var item in await query
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            ReadRow(
                request.Scope,
                item.Resource,
                item.Credential,
                allowed[item.Credential.CredentialKey],
                false,
                request.CanReadField);
        }
    }

    private void ReadRow(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        ScimDeviceCredentialRecord row,
        CustomField field,
        bool forMutation,
        Func<string, string, bool>? ordinary
    )
    {
        var storage = field.Storage;
        if (scope.TenantId != resource.TenantId
            || scope.SourceId != resource.SourceId
            || row.StorageKey != resource.StorageKey
            || row.SchemaId != storage.SchemaId
            || row.Attribute != storage.Name
            || row.CredentialKey != ScimIdentityReservation.KeyFor(resource.StorageKey, storage.SchemaId, storage.Name))
        {
            throw ConfigurationFailure();
        }

        var value = Open(scope, resource, storage, row) ?? throw ConfigurationFailure();
        if (forMutation)
        {
            field.Parent[field.Attribute.Name] = value;
        }
        else
        {
            ReleaseCustom(scope, resource.Id, field, value, ordinary);
        }
    }

    private async Task StageCustomReturnedAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        JsonObject desired,
        JsonObject? previous,
        List<string> changes,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var current = CustomFields(type, desired);
        var prior = previous is null
            ? []
            : CustomFields(type, previous);

        foreach (var path in current.Keys.Union(prior.Keys, StringComparer.Ordinal))
        {
            current.TryGetValue(path, out var next);
            prior.TryGetValue(path, out var old);
            if (JsonNode.DeepEquals(next?.Value, old?.Value))
            {
                continue;
            }

            var field = next ?? old ?? throw new InvalidOperationException("A changed custom field path has a value.");
            var storage = field.Storage;
            var key = ScimIdentityReservation.KeyFor(resource.StorageKey, storage.SchemaId, storage.Name);
            var row = await db
                .Set<ScimDeviceCredentialRecord>()
                .AsTracking()
                .SingleOrDefaultAsync(item => item.CredentialKey == key, cancellationToken)
                .ConfigureAwait(false);

            if (row is not null
                && (!row.Returnable
                    || row.StorageKey != resource.StorageKey
                    || row.SchemaId != storage.SchemaId
                    || row.Attribute != storage.Name))
            {
                throw ConfigurationFailure();
            }

            if (next?.Value is not { } value)
            {
                if (row is not null)
                {
                    session.Approve(db.Remove(row));
                }
            }
            else
            {
                var element = JsonSerializer.SerializeToElement(value);
                ScimProtectedReferences.Validate(scope, type, field.Attribute, element);
                var payload = Seal(scope, resource, storage, element);
                if (row is null)
                {
                    session.Approve(
                        db.Add(
                            new ScimDeviceCredentialRecord
                            {
                                StorageKey = resource.StorageKey,
                                CredentialKey = key,
                                SchemaId = storage.SchemaId,
                                Attribute = storage.Name,
                                Returnable = true,
                                AssignmentId = session.OperationId,
                                Ciphertext = payload,
                            }));
                }
                else
                {
                    var entry = db.Entry(row);
                    entry.Property(item => item.Ciphertext)
                        .CurrentValue = payload;

                    entry.Property(item => item.AssignmentId)
                        .CurrentValue = session.OperationId;

                    session.Approve(entry);
                }
            }

            changes.Add(storage.SchemaId + ":" + field.Path);
        }
    }
}
