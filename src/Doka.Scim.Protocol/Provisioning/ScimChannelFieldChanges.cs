namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Lists the fields that differ between two canonical representations of a resource, in the form of the channel
///     configuration.
/// </summary>
/// <remarks>
///     A complex single-valued attribute splits into its sub-attributes. A multi-valued attribute with a
/// <c>type</c> sub-attribute splits into one field per type value; its elements without a type form one field.
/// </remarks>
internal static class ScimChannelFieldChanges
{
    internal static List<ScimChannelFieldChange> Read(
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement after
    )
    {
        var changes = new List<ScimChannelFieldChange>();
        ReadSchema(changes, type, type.BaseSchema, before, after, true);
        foreach (var extension in type.Extensions)
        {
            ReadSchema(
                changes,
                type,
                extension.Schema,
                Member(before, extension.Schema.Id),
                Member(after, extension.Schema.Id),
                false);
        }

        return changes;
    }

    private static void ReadSchema(
        List<ScimChannelFieldChange> changes,
        ScimResourceTypeDefinition type,
        ScimSchemaDefinition schema,
        JsonElement before,
        JsonElement after,
        bool root
    )
    {
        var names = Names(before)
            .Concat(Names(after))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var name in names)
        {
            if (root
                && (name is ScimAttributeNames.Meta or ScimAttributeNames.Id or ScimAttributeNames.Schemas
                    || type.Extensions.Any(extension => extension.Schema.Id == name)))
            {
                continue;
            }

            var old = Member(before, name);
            var next = Member(after, name);
            if (!schema.TryGetAttribute(name, out var field)
                && !(root
                    && name == ScimAttributeNames.ExternalId
                    && type.TryResolveAttribute(null, name, null, out field)))
            {
                Add(changes, new ScimChannelField(schema.Id, name), null, true, old, next);
                continue;
            }

            if (field is { Type: ScimAttributeType.Complex, MultiValued: false })
            {
                foreach (var child in field.SubAttributes)
                {
                    Add(
                        changes,
                        new ScimChannelField(schema.Id, name + "." + child.Name),
                        child,
                        field.Mutability != ScimMutability.ReadOnly,
                        Member(old, child.Name),
                        Member(next, child.Name));
                }

                continue;
            }

            if (field.MultiValued
                && field.TryGetSubAttribute(ScimAttributeNames.Type, out _))
            {
                ReadTyped(changes, schema.Id, field, old, next);
                continue;
            }

            Add(changes, new ScimChannelField(schema.Id, name), field, true, old, next);
        }
    }

    private static void ReadTyped(
        List<ScimChannelFieldChange> changes,
        string schemaId,
        ScimAttributeDefinition field,
        JsonElement before,
        JsonElement after
    )
    {
        var old = ByType(before);
        var next = ByType(after);
        var keys = old
            .Keys
            .Concat(next.Keys)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var key in keys)
        {
            var path = key.Length == 0
                ? field.Name
                : field.Name + "[type eq " + JsonSerializer.Serialize(key[1..]) + "]";

            Add(
                changes,
                new ScimChannelField(schemaId, path),
                field,
                true,
                Elements(old.GetValueOrDefault(key)),
                Elements(next.GetValueOrDefault(key)));
        }
    }

    /// <summary>Groups list elements by type value; the empty key holds elements without a text type.</summary>
    private static Dictionary<string, List<JsonElement>> ByType(
        JsonElement list
    )
    {
        var groups = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        if (list.ValueKind != JsonValueKind.Array)
        {
            return groups;
        }

        foreach (var item in list.EnumerateArray())
        {
            var typeValue = Member(item, ScimAttributeNames.Type);
            var key = typeValue.ValueKind == JsonValueKind.String
                ? "=" + typeValue.GetString()
                : string.Empty;

            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups.Add(key, group);
            }

            group.Add(item);
        }

        return groups;
    }

    private static JsonElement Elements(
        List<JsonElement>? items
    ) => items is null
        ? default
        : JsonSerializer.SerializeToElement(items);

    private static void Add(
        List<ScimChannelFieldChange> changes,
        ScimChannelField field,
        ScimAttributeDefinition? definition,
        bool parentWritable,
        JsonElement before,
        JsonElement after
    )
    {
        if (Assigned(before) == Assigned(after)
            && (!Assigned(before) || JsonElement.DeepEquals(before, after)))
        {
            return;
        }

        changes.Add(
            new ScimChannelFieldChange(
                field,
                before,
                after,
                !ScimChannelValueComparison.Equal(definition, before, after),
                definition is not null && parentWritable && definition.Mutability != ScimMutability.ReadOnly));
    }

    private static IEnumerable<string> Names(
        JsonElement value
    ) => value.ValueKind == JsonValueKind.Object
        ? value
            .EnumerateObject()
            .Select(member => member.Name)
        : [];

    private static JsonElement Member(
        JsonElement value,
        string name
    ) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var member)
        ? member
        : default;

    internal static bool Assigned(
        JsonElement value
    ) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => false,
        JsonValueKind.Array => value.GetArrayLength() > 0,
        _ => true,
    };
}
