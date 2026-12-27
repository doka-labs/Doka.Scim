namespace Doka.Scim.Protocol.Patch;

/// <summary>
///     Collects the fields the operations of a PATCH address, each at the state of the resource the operation found.
/// </summary>
/// <remarks>
///     WHY: The origin of a field moves to the channel that sent it. Which elements a selector means is known only
///     against the state between two operations, so the applicator records them while it applies the operation.
/// </remarks>
internal sealed class ScimPatchTargets
{
    private readonly HashSet<string> _members = new(StringComparer.Ordinal);
    private readonly HashSet<(string SchemaId, string Path)> _paths = [];
    private readonly HashSet<(string SchemaId, string Attribute, string TypeKey)> _types = [];

    /// <summary>Gets the ids of the Group members sent without their type, which the store derives.</summary>
    internal IReadOnlySet<string> MembersWithoutType => _members;

    /// <summary>Adds an attribute, or one sub-attribute, with every part of its value.</summary>
    internal void Add(
        string schemaId,
        string path
    ) => _paths.Add((schemaId, path));

    /// <summary>Adds the type value of one list element, or the whole attribute if its elements have no type.</summary>
    internal void AddElement(
        string schemaId,
        ScimAttributeDefinition attribute,
        JsonElement element
    )
    {
        if (!ScimChannelElements.IsTyped(attribute))
        {
            Add(schemaId, attribute.Name);

            return;
        }

        var typeValue = Text(element, ScimAttributeNames.Type);
        if (typeValue is null
            && schemaId == ScimIdentitySchemas.Group.Id
            && attribute.Name == ScimAttributeNames.Members
            && Text(element, ScimAttributeNames.Value) is { } member)
        {
            _members.Add(member);

            return;
        }

        _types.Add((schemaId, attribute.Name, ScimChannelElements.Key(attribute, typeValue)));
    }

    /// <summary>Gets whether an operation addressed the field.</summary>
    internal bool Covers(
        ScimChannelFieldChange field
    )
    {
        var schemaId = field.Field.SchemaId;
        var path = ScimChannelElements.AttributePath(field.Field.Path);
        var separator = path.IndexOf('.', StringComparison.Ordinal);

        return _paths.Contains((schemaId, path))
            || (separator > 0 && _paths.Contains((schemaId, path[..separator])))
            || (field.TypeKey is { } key && _types.Contains((schemaId, path, key)));
    }

    private static string? Text(
        JsonElement element,
        string name
    )
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // WHY: The value of an operation keeps the spelling of its member names, which SCIM compares without case.
        var value = element
            .EnumerateObject()
            .FirstOrDefault(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Value;

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }
}
