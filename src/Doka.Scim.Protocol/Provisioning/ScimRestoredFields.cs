namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     The fields of a PATCH whose stored spelling a write put back, because the sent value equals the stored one and
///     the caller may not replace it.
/// </summary>
/// <remarks>
///     WHY: A full event replays the recorded PATCH and is not published when the result differs from the stored
///     resource. The PATCH alone would give the sent spelling, so it also has to name the stored one.
/// </remarks>
internal sealed class ScimRestoredFields
{
    private readonly List<(string SchemaId, string Attribute, string? Child)> _fields = [];

    /// <summary>Notes an attribute whose stored value replaces the sent one, unless both are spelled alike.</summary>
    internal void Add(
        string schemaId,
        ScimAttributeDefinition attribute,
        JsonNode? stored,
        JsonNode? sent
    )
    {
        if (attribute is { MultiValued: false, Type: ScimAttributeType.Complex }
            && stored is JsonObject storedObject
            && sent is JsonObject sentObject)
        {
            foreach (var child in attribute.SubAttributes.Where(child => child.Mutability != ScimMutability.ReadOnly))
            {
                AddChild(schemaId, attribute, child, storedObject[child.Name], sentObject[child.Name]);
            }
        }
        else if (!SameSpelling(stored, sent))
        {
            Add(schemaId, attribute.Name, null);
        }
    }

    /// <summary>
    ///     Notes a sub-attribute whose stored value replaces the sent one, unless both are spelled alike. In a list it
    ///     stands for the whole list, because a path cannot name one element of it for certain.
    /// </summary>
    internal void AddChild(
        string schemaId,
        ScimAttributeDefinition attribute,
        ScimAttributeDefinition child,
        JsonNode? stored,
        JsonNode? sent
    )
    {
        if (!SameSpelling(stored, sent))
        {
            Add(
                schemaId,
                attribute.Name,
                attribute.MultiValued
                    ? null
                    : child.Name);
        }
    }

    /// <summary>Notes a field by its attribute name or <c>attribute.subAttribute</c>.</summary>
    internal void Add(
        ScimChannelField field
    )
    {
        var dot = field.Path.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            Add(field.SchemaId, field.Path, null);
        }
        else
        {
            Add(field.SchemaId, field.Path[..dot], field.Path[(dot + 1)..]);
        }
    }

    /// <summary>Notes a whole attribute, or one sub-attribute of a single-valued one.</summary>
    internal void Add(
        string schemaId,
        string attribute,
        string? child
    )
    {
        if (!_fields.Contains((schemaId, attribute, child)))
        {
            _fields.Add((schemaId, attribute, child));
        }
    }

    /// <summary>Builds the SCIM PATCH operations that set each noted field to its value in the stored body.</summary>
    internal JsonArray Operations(
        ScimResourceTypeDefinition type,
        JsonObject stored
    )
    {
        var operations = new JsonArray();
        foreach (var (schemaId, attribute, child) in _fields)
        {
            var value = Container(type, stored, schemaId)?[attribute];
            if (child is not null)
            {
                value = (value as JsonObject)?[child];
            }

            if (value is null)
            {
                continue;
            }

            operations.Add(
                new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
                    [ScimMessageMembers.Path] = (schemaId == type.BaseSchema.Id
                            ? string.Empty
                            : schemaId + ":")
                        + attribute
                        + (child is null
                            ? string.Empty
                            : "." + child),
                    [ScimMessageMembers.Value] = value.DeepClone(),
                });
        }

        return operations;
    }

    private static bool SameSpelling(
        JsonNode? stored,
        JsonNode? sent
    ) => JsonNode.DeepEquals(stored, sent)
        && ScimChannelFieldChanges.SameSpelling(
            JsonSerializer.SerializeToElement(stored),
            JsonSerializer.SerializeToElement(sent));

    private static JsonObject? Container(
        ScimResourceTypeDefinition type,
        JsonObject document,
        string schemaId
    )
    {
        if (schemaId == type.BaseSchema.Id)
        {
            return document;
        }

        // WHY: The attributes of a Bluetooth pairing method lie in an object inside the Bluetooth extension.
        return document[schemaId] as JsonObject
            ?? type
                .Extensions
                .Where(extension => ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, schemaId, out _))
                .Select(extension => (document[extension.Schema.Id] as JsonObject)?[schemaId] as JsonObject)
                .FirstOrDefault();
    }
}
