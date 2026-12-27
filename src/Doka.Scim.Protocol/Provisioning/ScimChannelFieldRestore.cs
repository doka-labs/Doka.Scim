namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Puts the stored values of kept fields back into the canonical body that a write would store.</summary>
internal static class ScimChannelFieldRestore
{
    internal static void Apply(
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        IReadOnlyList<ScimChannelFieldChange> kept,
        ScimRestoredFields restored
    )
    {
        foreach (var change in kept.Where(change => change.TypeKey is null))
        {
            var container = Container(type, desired, change.Field.SchemaId);
            var path = change.Field.Path;
            var dot = path.IndexOf('.', StringComparison.Ordinal);
            if (dot >= 0)
            {
                container = container[path[..dot]] as JsonObject
                    ?? throw new InvalidOperationException("The complex attribute of a kept field is missing.");

                path = path[(dot + 1)..];
            }

            container[path] = JsonSerializer.SerializeToNode(change.Before);
            restored.Add(change.Field);
        }

        foreach (var list in kept
            .Where(change => change.TypeKey is not null)
            .GroupBy(change => (change.Field.SchemaId, change.Definition)))
        {
            var attribute = list.Key.Definition
                ?? throw new InvalidOperationException("The list of a kept field is not declared.");

            var types = list
                .Select(change => change.TypeKey)
                .ToHashSet(StringComparer.Ordinal);

            if (Container(type, previous, list.Key.SchemaId)[attribute.Name] is not JsonArray stored
                || Container(type, desired, list.Key.SchemaId)[attribute.Name] is not JsonArray current)
            {
                throw new InvalidOperationException("The list of a kept field is missing.");
            }

            ScimChannelElements.Restore(attribute, stored, current, types.Contains);
            restored.Add(list.Key.SchemaId, attribute.Name, null);
        }
    }

    private static JsonObject Container(
        ScimResourceTypeDefinition type,
        JsonObject document,
        string schemaId
    ) => schemaId == type.BaseSchema.Id
        ? document
        : document[schemaId] as JsonObject
        ?? throw new InvalidOperationException("The extension of a kept field is missing.");
}
