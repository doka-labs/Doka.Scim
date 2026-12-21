namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Lists the fields a channel sent in a write, whether or not their values changed.</summary>
/// <remarks>
///     Every field a channel sends is a write of that channel, so a higher or equal rank that resends the stored value
///     takes over its origin. A PATCH target names a top-level attribute or one sub-attribute of a complex
///     single-valued attribute; a target in a list covers every field of that attribute.
/// </remarks>
internal static class ScimChannelSubmission
{
    /// <summary>Reads the assigned fields of a replacement body.</summary>
    internal static IReadOnlyList<ScimChannelFieldChange> FromBody(
        ScimResourceTypeDefinition type,
        JsonElement body
    ) => ScimChannelFieldChanges.Read(type, default, body);

    /// <summary>Reads the fields of the resulting body that the PATCH operations target.</summary>
    internal static IReadOnlyList<ScimChannelFieldChange> FromPatch(
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimPatchOperation> operations,
        JsonElement after
    )
    {
        var targets = operations
            .SelectMany(operation => operation.Assignments)
            .Select(assignment => assignment.Path)
            .ToList();

        return ScimChannelFieldChanges
            .Read(type, default, after)
            .Where(field => targets.Any(path => Covers(path, field.Field)))
            .ToList();
    }

    private static bool Covers(
        ScimPatchPath path,
        ScimChannelField field
    )
    {
        if (path.SchemaId != field.SchemaId)
        {
            return false;
        }

        var name = path.Parent.Name;
        if (path is { Child: { } child, Selector: null, Parent.MultiValued: false })
        {
            return field.Path == name + "." + child.Name;
        }

        return field.Path == name
            || field.Path.StartsWith(name + ".", StringComparison.Ordinal)
            || field.Path.StartsWith(name + "[", StringComparison.Ordinal);
    }
}
