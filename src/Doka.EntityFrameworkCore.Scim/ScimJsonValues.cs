namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reads JSON that the store wrote itself or that the protocol already bound to the expected shape.</summary>
internal static class ScimJsonValues
{
    /// <summary>Reads a value whose JSON null would break the writer's contract.</summary>
    internal static T Required<T>(
        string json
    )
        where T : class => JsonSerializer.Deserialize<T>(json) ?? throw Missing<T>();

    /// <summary>Reads a value whose JSON null would break the writer's contract.</summary>
    internal static T Required<T>(
        JsonElement json
    )
        where T : class => json.Deserialize<T>() ?? throw Missing<T>();

    /// <summary>Wraps a resource document, which the protocol always carries as a JSON object.</summary>
    internal static JsonObject Object(
        JsonElement document
    ) => JsonObject.Create(document) ?? throw new InvalidOperationException("Expected a JSON object, found null.");

    /// <summary>Returns an array item that the document's writer or the protocol binder never leaves null.</summary>
    internal static JsonNode Item(
        JsonNode? item
    ) => item ?? throw new InvalidOperationException("The JSON array holds a null item.");

    extension(
        JsonElement value
    )
    {
        /// <summary>Returns the string of an element that the protocol binder or the store established.</summary>
        internal string GetRequiredString() => value.GetString()
            ?? throw new InvalidOperationException("The JSON element is null where the caller established a string.");
    }

    extension(
        JsonNode node
    )
    {
        /// <summary>Gets a member that the document's writer or the protocol binder always sets.</summary>
        internal JsonNode RequiredMember(
            string name
        ) => node[name] ?? throw new InvalidOperationException($"The JSON document lacks its {name} member.");

        /// <summary>Gets an array item that the document's writer or the protocol binder never leaves null.</summary>
        internal JsonNode RequiredItem(
            int index
        ) => Item(node[index]);
    }

    private static InvalidOperationException Missing<T>() => new($"Expected a JSON {typeof(T).Name}, found null.");
}
