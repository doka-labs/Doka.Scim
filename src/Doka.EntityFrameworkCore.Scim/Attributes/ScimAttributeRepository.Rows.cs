namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimAttributeRepository
{
    private static void WriteObject(
        List<ScimAttributeRecord> rows,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        ScimSchemaDefinition schema,
        JsonElement fields,
        ScimAttributeRecord root,
        bool baseScope
    )
    {
        foreach (var property in fields.EnumerateObject())
        {
            if (baseScope
                && (IsDedicated(type, property.Name)
                    || type.Extensions.Any(extension => extension.Schema.Id == property.Name)))
            {
                continue;
            }

            if (ScimDeviceSchemas.TryGetBlePairingMethod(schema, property.Name, out var method))
            {
                var methodRoot = AddRow(
                    rows,
                    resource,
                    method.Id,
                    "",
                    null,
                    root.NodeNumber,
                    0);

                WriteObject(
                    rows,
                    resource,
                    type,
                    method,
                    property.Value,
                    methodRoot,
                    false);

                continue;
            }

            if (!schema.TryGetAttribute(property.Name, out var attribute))
            {
                throw UnknownField();
            }

            WriteField(
                rows,
                resource,
                schema,
                attribute,
                attribute.Name,
                property.Value,
                root.NodeNumber);
        }
    }

    private static void WriteField(
        List<ScimAttributeRecord> rows,
        ScimResourceRecord resource,
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field,
        string path,
        JsonElement value,
        int parent
    )
    {
        if (ScimDeviceCredentialStore.IsKnownReturnable(schema.Id, field))
        {
            return;
        }

        if (field.RequiresProtectedStorage)
        {
            throw new InvalidOperationException("A protected attribute requires the protected store.");
        }

        if (value.ValueKind == JsonValueKind.Null
            && !ScimDeviceSchemas.IsExplicitNullMarker(schema, field))
        {
            return;
        }

        if (field.MultiValued)
        {
            var position = 0;
            foreach (var element in value.EnumerateArray())
            {
                WriteElement(
                    rows,
                    resource,
                    schema,
                    field,
                    path,
                    element,
                    parent,
                    position++);
            }
        }
        else
        {
            WriteElement(
                rows,
                resource,
                schema,
                field,
                path,
                value,
                parent,
                0);
        }
    }

    private static void WriteElement(
        List<ScimAttributeRecord> rows,
        ScimResourceRecord resource,
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field,
        string path,
        JsonElement value,
        int parent,
        int position
    )
    {
        var row = AddRow(
            rows,
            resource,
            schema.Id,
            path,
            field.Type,
            parent,
            position);

        switch (field.Type)
        {
            case ScimAttributeType.Boolean:
                row.BooleanValue = value.GetBoolean();
                break;
            case ScimAttributeType.Text:
                var text = value.GetRequiredString();
                row.StoreText(text);
                if ((schema.Id == ScimIdentitySchemas.EnterpriseUser.Id && path == ScimAttributePaths.ManagerValue)
                    || (schema.Id == ScimSchemaUris.EndpointApplications
                        && path == ScimAttributePaths.ApplicationsValue))
                {
                    row.ManagerTargetKey = ScimIdentityReservation.KeyFor(resource.TenantId, resource.SourceId, text);
                }

                break;
            case ScimAttributeType.Reference:
                row.ReferenceValue = value.GetString();
                break;
            case ScimAttributeType.Binary:
                if (!ScimBinaryValue.TryDecode(field, value.GetString(), out var bytes))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidValue,
                        "The binary value is outside the attribute's encoding contract.");
                }

                row.BinaryValue = bytes;
                break;
            case ScimAttributeType.WholeNumber:
            case ScimAttributeType.FractionalNumber:
                if (value.ValueKind != JsonValueKind.Null)
                {
                    row.NumberLexeme = value.GetRawText();
                    row.NumberOrder = ScimOrderedValues.ForNumber(row.NumberLexeme);
                }

                break;
            case ScimAttributeType.DateTime:
                row.DateTimeLexeme = value.GetRequiredString();
                (row.DateTimeOrder, row.HasTimeZone) = ScimOrderedValues.ForDateTime(row.DateTimeLexeme);
                break;
            case ScimAttributeType.Complex:
                foreach (var child in value.EnumerateObject())
                {
                    if (!field.TryGetSubAttribute(child.Name, out var definition))
                    {
                        throw UnknownField();
                    }

                    WriteField(
                        rows,
                        resource,
                        schema,
                        definition,
                        path + "." + definition.Name,
                        child.Value,
                        row.NodeNumber);
                }

                break;
            default:
                throw UnknownField();
        }

        row.PrepareSearch(field, value);
    }

    private static ScimAttributeRecord AddRow(
        List<ScimAttributeRecord> rows,
        ScimResourceRecord resource,
        string schemaId,
        string path,
        ScimAttributeType? dataType,
        int? parent,
        int position
    )
    {
        var row = new ScimAttributeRecord
        {
            StorageKey = resource.StorageKey,
            NodeNumber = rows.Count + 1,
            ParentNumber = parent,
            Position = position,
            SchemaId = schemaId,
            AttributePath = path,
            FieldKey = ScimIdentityReservation.KeyFor(resource.ResourceType, schemaId, path),
            DataType = dataType,
        };

        rows.Add(row);

        return row;
    }
}
