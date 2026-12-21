namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Puts the stored value of one field back into the canonical body that a write would store.</summary>
internal static class ScimChannelFieldRestore
{
    private const string TypeFilter = "[type eq ";

    internal static void Apply(
        ScimResourceTypeDefinition type,
        JsonObject desired,
        ScimChannelFieldChange change
    )
    {
        var schemaId = change.Field.SchemaId;
        var schema = schemaId == type.BaseSchema.Id
            ? type.BaseSchema
            : type.Extensions.Single(extension => extension.Schema.Id == schemaId)
                .Schema;

        var container = schemaId == type.BaseSchema.Id
            ? desired
            : desired[schemaId] as JsonObject
            ?? throw new InvalidOperationException("The extension of a kept field is missing.");

        var path = change.Field.Path;
        var filter = path.IndexOf(TypeFilter, StringComparison.Ordinal);
        if (filter >= 0)
        {
            var typeValue = JsonSerializer.Deserialize<string>(path[(filter + TypeFilter.Length)..^1]);
            Elements(container, path[..filter], item => Text(item) == typeValue, change.Before);
            return;
        }

        var dot = path.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            var parent = container[path[..dot]] as JsonObject
                ?? throw new InvalidOperationException("The complex attribute of a kept field is missing.");

            Set(parent, path[(dot + 1)..], change.Before);
            return;
        }

        if (schema.TryGetAttribute(path, out var field)
            && field.MultiValued
            && field.TryGetSubAttribute(ScimAttributeNames.Type, out _))
        {
            Elements(container, path, item => Text(item) is null, change.Before);
            return;
        }

        Set(container, path, change.Before);
    }

    /// <summary>Replaces the list elements of one type value with the stored ones.</summary>
    private static void Elements(
        JsonObject container,
        string name,
        Func<JsonNode?, bool> selected,
        JsonElement stored
    )
    {
        var list = container[name] as JsonArray ?? [];
        var retained = list
            .Where(item => !selected(item))
            .Select(item => item?.DeepClone())
            .Concat(
                stored.ValueKind == JsonValueKind.Array
                    ? stored
                        .EnumerateArray()
                        .Select(item => JsonSerializer.SerializeToNode(item))
                    : [])
            .ToArray();

        container[name] = new JsonArray(retained);
    }

    private static string? Text(
        JsonNode? item
    ) => item is JsonObject element
        && element[ScimAttributeNames.Type] is JsonValue value
        && value.TryGetValue<string>(out var text)
            ? text
            : null;

    private static void Set(
        JsonObject container,
        string name,
        JsonElement stored
    )
    {
        if (stored.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            container.Remove(name);
        }
        else
        {
            container[name] = JsonSerializer.SerializeToNode(stored);
        }
    }
}
