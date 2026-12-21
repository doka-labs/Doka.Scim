namespace Doka.Scim.Protocol.Projection;

public sealed partial class ScimResourceProjection
{
    /// <summary>Builds a new representation. Unknown properties and ungranted values never enter the result.</summary>
    public JsonObject Apply(
        JsonElement resource
    )
    {
        var baseId = _resourceType.BaseSchema.Id;
        if (!_allowedSchemas.Contains(baseId)
            || !_allowedFields.Contains((baseId, ScimAttributeNames.Id))
            || !_allowedFields.Contains((baseId, ScimAttributeNames.Schemas)))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
        }

        var result = new JsonObject();
        var schemas = new JsonArray(baseId);
        foreach (var member in resource.EnumerateObject())
        {
            var name = member.Name;
            if (string.Equals(name, ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var declared in member.Value.EnumerateArray())
                {
                    var extension = _resourceType.FindExtensionObject(declared.GetString());
                    if (extension is not null
                        && _allowedSchemas.Contains(extension.Id))
                    {
                        schemas.Add(extension.Id);
                    }
                }
            }
            else if (_resourceType.FindExtensionObject(name) is { } extension)
            {
                if (_allowedSchemas.Contains(extension.Id))
                {
                    var fields = ReadObject(member.Value, extension);
                    if (fields.Count != 0)
                    {
                        result[extension.Id] = fields;
                    }
                }
            }
            else
            {
                AddTopLevel(result, _resourceType.BaseSchema, name, member);
            }
        }

        result[ScimAttributeNames.Schemas] = schemas;

        return result;
    }

    private JsonObject ReadObject(
        JsonElement value,
        ScimSchemaDefinition schema
    )
    {
        var result = new JsonObject();
        foreach (var property in value.EnumerateObject())
        {
            var name = property.Name;
            if (ScimDeviceSchemas.TryGetBlePairingMethod(schema, name, out var method))
            {
                if (_allowedSchemas.Contains(method.Id)
                    && ReadObject(property.Value, method) is { Count: > 0 } nested)
                {
                    result[method.Id] = nested;
                }
            }
            else
            {
                AddTopLevel(result, schema, name, property);
            }
        }

        return result;
    }

    internal static string? ReturnedDisplayName(
        string schemaId,
        string? value
    ) => value is { Length: 0 } && schemaId == ScimIdentitySchemas.User.Id
        ? null
        : value;

    private void AddTopLevel(
        JsonObject output,
        ScimSchemaDefinition schema,
        string name,
        JsonProperty property
    )
    {
        var schemaId = schema.Id;
        if (!schema.TryGetAttribute(name, out var field)
            && !_resourceType.TryResolveAttribute(schemaId, name, null, out field))
        {
            return;
        }

        if (property.Value.ValueKind == JsonValueKind.Null
            && ScimDeviceSchemas.IsExplicitNullMarker(schema, field))
        {
            if (IncludesField(schemaId, field.Name))
            {
                output[field.Name] = null;
            }

            return;
        }

        if (string.Equals(field.Name, ScimAttributeNames.DisplayName, StringComparison.OrdinalIgnoreCase)
            && property.Value.ValueKind == JsonValueKind.String
            && ReturnedDisplayName(schemaId, property.Value.GetString()) is null)
        {
            return;
        }

        var selected = ReadValue(field, property.Value, schemaId, field.Name);
        if (selected is not null)
        {
            output[field.Name] = selected;
        }
    }

    private JsonNode? ReadValue(
        ScimAttributeDefinition field,
        JsonElement value,
        string schemaId,
        string path
    )
    {
        if (value.ValueKind == JsonValueKind.Null
            || !IncludesField(schemaId, path))
        {
            return null;
        }

        if (field.MultiValued
            && value.ValueKind != JsonValueKind.Array)
        {
            throw InvalidStoredValue();
        }

        if (field.Type != ScimAttributeType.Complex)
        {
            var certificate = field.Type == ScimAttributeType.Binary
                && schemaId == ScimIdentitySchemas.User.Id
                && path.Equals(ScimAttributePaths.X509CertificatesValue, StringComparison.OrdinalIgnoreCase);

            if (!field.MultiValued)
            {
                CheckPrimitiveValue(field, value, certificate);
                return JsonValue.Create(value.Clone());
            }

            foreach (var element in value.EnumerateArray())
            {
                CheckPrimitiveValue(field, element, certificate);
            }

            return JsonArray.Create(value.Clone());
        }

        if (!field.MultiValued)
        {
            return ProjectElement(field, value, schemaId, path);
        }

        var list = new JsonArray();
        foreach (var element in value.EnumerateArray())
        {
            if (ProjectElement(field, element, schemaId, path) is { } projected)
            {
                list.Add(projected);
            }
        }

        return list.Count != 0
            ? list
            : null;
    }

    private JsonObject? ProjectElement(
        ScimAttributeDefinition field,
        JsonElement value,
        string schemaId,
        string path
    )
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw InvalidStoredValue();
        }

        JsonObject? output = null;
        foreach (var property in value.EnumerateObject())
        {
            if (field.TryGetSubAttribute(property.Name, out var child)
                && ReadValue(child, property.Value, schemaId, path + "." + child.Name) is { } result)
            {
                (output ??= new JsonObject())[child.Name] = result;
            }
        }

        return output;
    }

    private static void CheckPrimitiveValue(
        ScimAttributeDefinition field,
        JsonElement value,
        bool certificate
    )
    {
        if (!ScimPrimitiveValue.IsValid(field, value, certificate))
        {
            throw InvalidStoredValue();
        }
    }
}
