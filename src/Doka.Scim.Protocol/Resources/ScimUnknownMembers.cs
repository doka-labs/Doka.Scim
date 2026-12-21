namespace Doka.Scim.Protocol.Resources;

/// <summary>Finds request members that no schema of the resource type defines.</summary>
/// <remarks>
///     WHY: The binder drops such members without a trace. A host that wants to see or refuse them needs their names
///     before the binder runs, on every write path alike.
/// </remarks>
internal static class ScimUnknownMembers
{
    /// <summary>Reports each undefined member of a resource body by its attribute path.</summary>
    internal static void ScanResource(
        ScimResourceTypeDefinition type,
        JsonElement resource,
        Action<string> unknown
    ) => ScanObjectMembers(type, resource, false, unknown);

    /// <summary>
    ///     Reports each undefined member of a resource body or of a PATCH value without a path. A PATCH value may
    ///     also name an attribute by its schema URN or as <c>parent.child</c>, as the PATCH path resolver accepts.
    /// </summary>
    private static void ScanObjectMembers(
        ScimResourceTypeDefinition type,
        JsonElement resource,
        bool qualifiedKeys,
        Action<string> unknown
    )
    {
        if (resource.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var member in resource.EnumerateObject())
        {
            if (Extension(type, member.Name) is { } extension)
            {
                ScanSchemaObject(extension.Schema, member.Value, unknown);
            }
            else if (type.TryResolveAttribute(null, member.Name, null, out var attribute))
            {
                ScanValue(attribute, attribute.Name, member.Value, unknown);
            }
            else if (qualifiedKeys
                && ScimFilterParser.TryParsePath(member.Name, out var path)
                && type.TryResolveAttribute(path.Schema, path.Attribute, path.SubAttribute, out var qualified))
            {
                ScanValue(qualified, member.Name, member.Value, unknown);
            }
            else
            {
                unknown(member.Name);
            }
        }
    }

    /// <summary>Reports each undefined member inside the values of the operations of a PATCH request.</summary>
    /// <remarks>An operation whose path names no attribute is left to the PATCH parser, which rejects it.</remarks>
    internal static void ScanPatch(
        ScimResourceTypeDefinition type,
        JsonElement request,
        Action<string> unknown
    )
    {
        if (request.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var member in request.EnumerateObject())
        {
            if (!string.Equals(member.Name, ScimMessageMembers.Operations, StringComparison.OrdinalIgnoreCase)
                || member.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var operation in member.Value.EnumerateArray())
            {
                ScanOperation(type, operation, unknown);
            }
        }
    }

    private static void ScanOperation(
        ScimResourceTypeDefinition type,
        JsonElement operation,
        Action<string> unknown
    )
    {
        if (operation.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string? path = null;
        JsonElement? value = null;
        foreach (var member in operation.EnumerateObject())
        {
            if (string.Equals(member.Name, ScimMessageMembers.Path, StringComparison.OrdinalIgnoreCase)
                && member.Value.ValueKind == JsonValueKind.String)
            {
                path = member.Value.GetString();
            }
            else if (string.Equals(member.Name, ScimMessageMembers.Value, StringComparison.OrdinalIgnoreCase))
            {
                value = member.Value;
            }
        }

        if (value is not { } assigned)
        {
            return;
        }

        if (path is null)
        {
            ScanObjectMembers(type, assigned, true, unknown);

            return;
        }

        // WHY: Only the attribute matters for the value's members; the element filter selects among existing values.
        var open = path.IndexOf('[', StringComparison.Ordinal);
        var close = path.LastIndexOf(']');
        var plain = open < 0
            ? path
            : path[..open]
            + (close >= 0
                ? path[(close + 1)..]
                : string.Empty);

        if (ScimFilterParser.TryParsePath(plain, out var parsed)
            && type.TryResolveAttribute(parsed.Schema, parsed.Attribute, parsed.SubAttribute, out var attribute))
        {
            ScanValue(attribute, plain, assigned, unknown);
        }
    }

    private static ScimSchemaExtension? Extension(
        ScimResourceTypeDefinition type,
        string name
    ) => type.Extensions.FirstOrDefault(extension => string.Equals(
        extension.Schema.Id,
        name,
        StringComparison.OrdinalIgnoreCase));

    private static void ScanSchemaObject(
        ScimSchemaDefinition schema,
        JsonElement value,
        Action<string> unknown
    )
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var member in value.EnumerateObject())
        {
            if (schema.TryGetAttribute(member.Name, out var attribute))
            {
                ScanValue(attribute, schema.Id + ":" + attribute.Name, member.Value, unknown);
            }
            else
            {
                unknown(schema.Id + ":" + member.Name);
            }
        }
    }

    private static void ScanValue(
        ScimAttributeDefinition attribute,
        string path,
        JsonElement value,
        Action<string> unknown
    )
    {
        if (attribute.Type != ScimAttributeType.Complex)
        {
            return;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                ScanObject(attribute, path, item, unknown);
            }

            return;
        }

        ScanObject(attribute, path, value, unknown);
    }

    private static void ScanObject(
        ScimAttributeDefinition attribute,
        string path,
        JsonElement value,
        Action<string> unknown
    )
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var member in value.EnumerateObject())
        {
            if (!attribute.TryGetSubAttribute(member.Name, out _))
            {
                unknown(path + "." + member.Name);
            }
        }
    }
}
