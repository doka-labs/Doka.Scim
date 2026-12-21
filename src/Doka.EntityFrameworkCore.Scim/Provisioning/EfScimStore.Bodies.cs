namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private ScimUser UserRow(
        ScimProvisioningScope scope,
        string key,
        JsonElement fields
    )
    {
        var name = String(fields, ScimAttributeNames.UserName)
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "A user name is required.");

        var comparison = PrepareName(name);
        var user = new ScimUser
        {
            StorageKey = key,
            UserName = name,
            ComparisonKey = comparison,
            ScopedNameKey = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, comparison),
            Active = Boolean(fields, ScimAttributeNames.Active),
        };

        ScimIdentitySearchKeys.Apply(user);

        return user;
    }

    private static bool IsUser(
        ScimResourceTypeDefinition type
    ) => type.BaseSchema.Id == ScimIdentitySchemas.User.Id;

    private static bool IsGroup(
        ScimResourceTypeDefinition type
    ) => type.BaseSchema.Id == ScimIdentitySchemas.Group.Id;

    private static string? String(
        JsonElement body,
        string key
    ) => body.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
        ? value.GetString()
        : null;

    private static bool? Boolean(
        JsonElement body,
        string key
    ) => body.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
        ? value.GetBoolean()
        : null;

    private static ScimResourceInput Bind(
        JsonObject body,
        ScimResourceTypeDefinition type
    ) => ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type);

    private static ScimResourceInput Rebind(
        JsonElement body,
        ScimResourceTypeDefinition type
    ) => ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type);

    private static ScimProtocolException UnsupportedCredential() => new(
        ScimHttpStatusCodes.NotImplemented,
        null,
        "This operation requires an integrated credential processor.");

    private static void RejectUnsupportedInputs(
        ScimResourceInput input
    )
    {
        if (!input.GetWriteOnlyValues()
            .IsEmpty)
        {
            throw UnsupportedCredential();
        }
    }

    private static JsonObject CanonicalBody(
        JsonElement input,
        ScimResourceTypeDefinition type
    )
    {
        var result = input.Deserialize<JsonObject>()
            ?? throw new InvalidOperationException("Expected a SCIM resource object.");

        result.Remove(ScimAttributeNames.Id);
        result.Remove(ScimAttributeNames.Meta);
        if (result[ScimAttributeNames.Schemas] is JsonArray { Count: > 1 } schemas)
        {
            result[ScimAttributeNames.Schemas] = JsonSerializer.SerializeToNode(
                schemas
                    .Select(id => ScimJsonValues
                        .Item(id)
                        .GetValue<string>())
                    .Order(StringComparer.Ordinal));
        }

        RemoveUnassigned(result, type, type.BaseSchema, null);

        return result;
    }

    private static void RemoveUnassigned(
        JsonObject obj,
        ScimResourceTypeDefinition type,
        ScimSchemaDefinition schema,
        ScimAttributeDefinition? parent
    )
    {
        foreach (var name in obj
            .Select(pair => pair.Key)
            .ToArray())
        {
            if (parent is null
                && obj[name] is JsonObject container)
            {
                var extension = schema == type.BaseSchema
                    ? type.Extensions.FirstOrDefault(entry => entry.Schema.Id == name)
                        ?.Schema
                    : null;

                if (extension is not null
                    || ScimDeviceSchemas.TryGetBlePairingMethod(schema, name, out extension))
                {
                    RemoveUnassigned(container, type, extension, null);
                    continue;
                }
            }

            ScimAttributeDefinition? field;
            if (parent is null)
            {
                schema.TryGetAttribute(name, out field);
            }
            else
            {
                parent.TryGetSubAttribute(name, out field);
            }

            if ((obj[name] is null && (field is null || !ScimDeviceSchemas.IsExplicitNullMarker(schema, field)))
                || obj[name] is JsonArray { Count: 0 })
            {
                obj.Remove(name);
            }
            else if (obj[name] is JsonObject nested
                && field is not null)
            {
                RemoveUnassigned(nested, type, schema, field);
            }
            else if (obj[name] is JsonArray array
                && field is not null)
            {
                foreach (var child in array.OfType<JsonObject>())
                {
                    RemoveUnassigned(child, type, schema, field);
                }
            }
        }
    }

    internal static ScimResourceSnapshot Snapshot(
        JsonObject body,
        ScimResourceRecord row
    )
    {
        body[ScimAttributeNames.Id] = row.Id;
        body[ScimAttributeNames.Meta] = new JsonObject
        {
            [ScimAttributeNames.ResourceType] = row.ResourceType,
            [ScimAttributeNames.Created] = new DateTimeOffset(row.CreatedUtcTicks, TimeSpan.Zero),
            [ScimAttributeNames.LastModified] = new DateTimeOffset(row.ModifiedUtcTicks, TimeSpan.Zero),
            [ScimAttributeNames.Version] = "\"" + row.Revision.ToString(CultureInfo.InvariantCulture) + "\"",
        };

        return new ScimResourceSnapshot(JsonSerializer.SerializeToElement(body), row.Revision);
    }

    private static ScimStoredResource ToStoredResource(
        ScimResourceSnapshot snapshot
    )
    {
        var document = snapshot.Resource;
        var meta = document.GetProperty(ScimAttributeNames.Meta);

        return new ScimStoredResource(
            document
                .GetProperty(ScimAttributeNames.Id)
                .GetRequiredString(),
            meta
                .GetProperty(ScimAttributeNames.ResourceType)
                .GetRequiredString(),
            String(document, ScimAttributeNames.UserName),
            String(document, ScimAttributeNames.ExternalId),
            String(document, ScimAttributeNames.DisplayName),
            Boolean(document, ScimAttributeNames.Active),
            meta
                .GetProperty(ScimAttributeNames.Created)
                .GetDateTimeOffset(),
            meta
                .GetProperty(ScimAttributeNames.LastModified)
                .GetDateTimeOffset(),
            snapshot.Revision);
    }
}
