namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    private static readonly Field[] s_pairingFields = ScimDeviceSchemas
        .BlePairingMethods
        .SelectMany(schema => schema
            .Attributes
            .Where(field => field.RequiresProtectedStorage && field.Returned != ScimReturned.Never)
            .Select(field => new Field(schema.Id, field.Name)))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static readonly Field[] s_endpointFields =
        [new(ScimDeviceSchemas.EndpointApp.Id, ScimAttributeNames.ClientToken)];

    internal static bool StoresReturnable(
        ScimAttributeDefinition field
    ) => field.RequiresProtectedStorage
        && field.Returned != ScimReturned.Never
        && field.Mutability != ScimMutability.WriteOnly;

    internal static bool IsKnownReturnable(
        string schemaId,
        ScimAttributeDefinition field
    ) => field.RequiresProtectedStorage
        && (s_pairingFields.Any(item => item.SchemaId == schemaId && item.Name == field.Name)
            || (schemaId == s_endpointFields[0].SchemaId && field.Name == s_endpointFields[0].Name));

    private static Field[] ReturnedFields(
        ScimResourceTypeDefinition type
    ) => type.BaseSchema.Id switch
    {
        var schema when schema == ScimDeviceSchemas.Device.Id => s_pairingFields,
        var schema when schema == ScimDeviceSchemas.EndpointApp.Id => s_endpointFields,
        _ => [],
    };

    private static JsonObject? Container(
        JsonObject body,
        Field field
    ) => field.SchemaId == ScimDeviceSchemas.EndpointApp.Id
        ? body
        : (body[BluetoothSchema] as JsonObject)?[field.SchemaId] as JsonObject;

    internal static ScimResourceSnapshot ForOrdinaryConsumers(
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot
    ) => SelectReturned(type, snapshot, static _ => false, null);

    internal ScimResourceSnapshot ForCompletion(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot
    )
    {
        if (ReturnedFields(type)
                .Length
            == 0
            && !HasCustomFields(type))
        {
            return snapshot;
        }

        var reader = scope.CreateCompletionReadScope();
        var id = snapshot
            .Resource
            .GetProperty(ScimAttributeNames.Id)
            .GetRequiredString();

        return SelectReturned(
            type,
            snapshot,
            field => scope.AllowsCompletionCredential(field.SchemaId, field.Name)
                && (field.SchemaId == ScimDeviceSchemas.EndpointApp.Id || reader.CanReadSchema(BluetoothSchema))
                && reader.CanReadField(field.SchemaId, field.Name)
                && MayDisclose(reader, id, field.SchemaId, field.Name)
                && reader.AllowsEnrollmentField(field.SchemaId, field.Name),
            null);
    }

    internal ScimResourceSnapshot ForCaller(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot
    )
    {
        if (ReturnedFields(type)
                .Length
            == 0
            && !HasCustomFields(type))
        {
            return snapshot;
        }

        var id = snapshot
            .Resource
            .GetProperty(ScimAttributeNames.Id)
            .GetRequiredString();

        return SelectReturned(
            type,
            snapshot,
            field => CanReleaseNativeCredential(scope, type, id, field.SchemaId, field.Name)
                && scope.AllowsEnrollmentField(field.SchemaId, field.Name),
            (field, value) =>
            {
                if (!MayReadCustom(scope, id, field, null))
                {
                    return false;
                }

                ReleaseCustom(scope, id, field, value, null);

                return true;
            });
    }

    private static ScimResourceSnapshot SelectReturned(
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot,
        Func<Field, bool> allowed,
        Func<CustomField, JsonNode, bool>? customRelease
    )
    {
        if (ReturnedFields(type)
                .Length
            == 0
            && !HasCustomFields(type))
        {
            return snapshot;
        }

        var document = ScimJsonValues.Required<JsonObject>(snapshot.Resource);
        var changed = false;
        foreach (var field in ReturnedFields(type))
        {
            var target = Container(document, field);
            if (target?.ContainsKey(field.Name) == true
                && !allowed(field))
            {
                changed |= target.Remove(field.Name);
            }
        }

        foreach (var field in CustomFields(type, document)
            .Values)
        {
            if (field.Value is not { } value)
            {
                continue;
            }

            if (customRelease?.Invoke(field, value.DeepClone()) != true)
            {
                field.Parent.Remove(field.Attribute.Name);
            }

            changed = true;
        }

        return changed
            ? ScimGrantedSnapshot.WithRedactedFields(snapshot, JsonSerializer.SerializeToElement(document))
            : snapshot;
    }

    internal async Task ReadReturnedAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        JsonObject body,
        bool forMutation,
        CancellationToken cancellationToken
    )
    {
        await ReadCustomAsync(
                db,
                scope,
                type,
                resource,
                body,
                forMutation,
                cancellationToken)
            .ConfigureAwait(false);

        var fields = ReturnedFields(type)
            .Where(field
                => forMutation
                || ((field.SchemaId == ScimDeviceSchemas.EndpointApp.Id || scope.CanReadSchema(BluetoothSchema))
                    && scope.CanReadField(field.SchemaId, field.Name)
                    && MayDisclose(scope, resource.Id, field.SchemaId, field.Name)))
            .ToArray();

        if (fields.Length == 0)
        {
            return;
        }

        if (resource.TenantId != scope.TenantId
            || resource.SourceId != scope.SourceId
            || resource.BaseSchemaId != type.BaseSchema.Id)
        {
            throw ConfigurationFailure();
        }

        var allowed = fields.ToDictionary(
            field => ScimIdentityReservation.KeyFor(resource.StorageKey, field.SchemaId, field.Name),
            StringComparer.Ordinal);

        var keys = allowed.Keys.ToArray();
        var rows = await db
            .Set<ScimDeviceCredentialRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == resource.StorageKey && row.Returnable && keys.Contains(row.CredentialKey))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in rows)
        {
            var field = allowed[row.CredentialKey];
            var target = Container(body, field);
            if (target is null
                || field.SchemaId != row.SchemaId
                || field.Name != row.Attribute)
            {
                throw ConfigurationFailure();
            }

            target[field.Name] = Open(scope, resource, field, row);
        }
    }

    internal async Task ReadPageAsync(
        DbContext db,
        ScimIdentitySearchRequest request,
        IQueryable<ScimResourceRecord> visible,
        ScimStoredResource[] page,
        Dictionary<string, JsonObject> bodies,
        CancellationToken cancellationToken
    )
    {
        await ReadCustomPageAsync(db, request, visible, page, bodies, cancellationToken)
            .ConfigureAwait(false);

        var allowed = new Dictionary<string, Field>(StringComparer.Ordinal);
        foreach (var field in ReturnedFields(request.ResourceType))
        {
            if (!(request.CanReadSchema?.Invoke(field.SchemaId) ?? field.SchemaId == request.ResourceType.BaseSchema.Id)
                || !request.CanReadField(field.SchemaId, field.Name)
                || (field.SchemaId != ScimDeviceSchemas.EndpointApp.Id
                    && request.CanReadSchema?.Invoke(BluetoothSchema) != true))
            {
                continue;
            }

            foreach (var item in page)
            {
                if (!MayDisclose(request.Scope, item.Id, field.SchemaId, field.Name))
                {
                    continue;
                }

                var key = ScimIdentityReservation.KeyFor(request.Scope.TenantId, request.Scope.SourceId, item.Id);
                allowed.Add(ScimIdentityReservation.KeyFor(key, field.SchemaId, field.Name), field);
            }
        }

        if (allowed.Count == 0)
        {
            return;
        }

        foreach (var item in await ReturnableRowsAsync(db, visible, allowed.Keys, cancellationToken)
            .ConfigureAwait(false))
        {
            var row = item.Credential;
            var field = allowed[row.CredentialKey];
            if (field.SchemaId != row.SchemaId
                || field.Name != row.Attribute
                || item.Resource.TenantId != request.Scope.TenantId
                || item.Resource.SourceId != request.Scope.SourceId
                || row.CredentialKey
                != ScimIdentityReservation.KeyFor(item.Resource.StorageKey, field.SchemaId, field.Name)
                || Container(bodies[item.Resource.StorageKey], field) is not { } target)
            {
                throw ConfigurationFailure();
            }

            target[field.Name] = Open(request.Scope, item.Resource, field, row);
        }
    }

    /// <summary>Loads the returnable credentials with the given keys whose resources the search may show.</summary>
    private static async Task<List<ReturnableRow>> ReturnableRowsAsync(
        DbContext db,
        IQueryable<ScimResourceRecord> visible,
        IEnumerable<string> credentialKeys,
        CancellationToken cancellationToken
    )
    {
        var keys = credentialKeys.ToArray();

        return await (from resource in visible
                join credential in db
                    .Set<ScimDeviceCredentialRecord>()
                    .AsNoTracking() on resource.StorageKey equals credential.StorageKey
                where credential.Returnable && keys.Contains(credential.CredentialKey)
                select new ReturnableRow(resource, credential))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record ReturnableRow(
        ScimResourceRecord Resource,
        ScimDeviceCredentialRecord Credential
    );
}
