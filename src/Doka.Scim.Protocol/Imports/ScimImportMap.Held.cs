namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimImportMap
{
    /// <summary>Refuses a merge patch that sets a mapped field that does not exist for the channel.</summary>
    /// <remarks>
    ///     WHY: Applying the rest would report success for a patch that was applied in part. The error equals the one
    ///     of an unmapped member, so it does not reveal that the field exists.
    ///     https://www.rfc-editor.org/rfc/rfc5789#section-2
    /// </remarks>
    private void RequireExisting(
        JsonElement document,
        ScimRestFieldAccess access
    )
    {
        foreach (var path in _fields
            .Where(binding => !Visible(binding, access.Exists))
            .Select(binding => binding.Field.SourcePath)
            .Where(path => !path.SequenceEqual(access.KeyField)))
        {
            if (ScimMergePatch.Read(document, path, out _, true) == ScimMergePatch.Effect.Set)
            {
                throw ScimRestRecordShape.Unheld();
            }
        }
    }

    /// <summary>
    ///     Refuses a member of a complex value, or of a complex list element, that is not null and that the target
    ///     cannot hold, and a list element of a type that does not exist for the channel.
    /// </summary>
    /// <remarks>
    ///     WHY: The SCIM layer ignores an unknown or hidden sub-attribute, so the record would drop the member
    ///     silently.
    /// </remarks>
    /// <param name="binding">The mapped field.</param>
    /// <param name="value">The converted value of the field.</param>
    /// <param name="access">The fields that exist for the channel, or null when only the schema decides.</param>
    private static void RequireSubAttributes(
        Binding binding,
        JsonElement value,
        ScimRestFieldAccess? access
    )
    {
        if (binding.Target.Type != ScimAttributeType.Complex)
        {
            return;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (access?.IsHiddenElement?.Invoke(binding.Schema.Id, binding.Target.Name, Node(item)) == true)
                {
                    throw ScimRestRecordShape.Unheld();
                }

                RequireMembers(binding, item, access);
            }
        }
        else
        {
            RequireMembers(binding, value, access);
        }
    }

    private static void RequireMembers(
        Binding binding,
        JsonElement value,
        ScimRestFieldAccess? access
    )
    {
        if (value.ValueKind == JsonValueKind.Object
            && value
                .EnumerateObject()
                .Any(member => member.Value.ValueKind != JsonValueKind.Null && !Holds(binding, member.Name, access)))
        {
            throw ScimRestRecordShape.Unheld();
        }
    }

    /// <summary>Gets whether the complex target has the sub-attribute and it exists for the channel.</summary>
    private static bool Holds(
        Binding binding,
        string name,
        ScimRestFieldAccess? access
    ) => binding.Target.SubAttributes.FirstOrDefault(sub => string.Equals(
            sub.Name,
            name,
            StringComparison.OrdinalIgnoreCase)) is { } found
        && access?.Exists(binding.Schema.Id, binding.Target.Name + "." + found.Name) != false;
}
