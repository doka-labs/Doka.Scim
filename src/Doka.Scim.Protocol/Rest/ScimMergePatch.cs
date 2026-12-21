namespace Doka.Scim.Protocol.Rest;

/// <summary>Reads what a JSON merge patch (RFC 7396) does to one path of the target document.</summary>
internal static class ScimMergePatch
{
    /// <summary>Reads the effect of the patch on the path, and the value the path has when the patch sets it.</summary>
    /// <remarks>
    ///     A null member removes its target, and an object member merges into its target. Any other value replaces
    ///     its target as it is, so below it a missing member or null removes the path instead of keeping it.
    /// </remarks>
    /// <param name="patch">The merge patch or the record.</param>
    /// <param name="path">The path of the field.</param>
    /// <param name="value">The value the path has when the patch sets it.</param>
    /// <param name="refuseUnheld">
    ///     Whether a value the record cannot hold is refused; otherwise it removes the path, as a file record of the
    ///     import channels does.
    /// </param>
    /// <exception cref="ScimProtocolException">
    ///     Status 400, when <paramref name="refuseUnheld" /> is set, for a patch that replaces a part of the path by a
    ///     value that is neither an object nor a list, or by a list where the path names a member: the record has
    ///     fields below that part and cannot hold the value itself.
    /// </exception>
    internal static Effect Read(
        JsonElement patch,
        ImmutableArray<string> path,
        out JsonElement value,
        bool refuseUnheld
    )
    {
        value = patch;
        var merging = true;
        foreach (var segment in path)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (!value.TryGetProperty(segment, out value))
                {
                    return merging
                        ? Effect.Kept
                        : Effect.Removed;
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                merging = false;
                if (!ScimJsonInput.TryParseArrayIndex(segment, out var index))
                {
                    return Unheld(refuseUnheld);
                }

                if (index >= value.GetArrayLength())
                {
                    return Effect.Removed;
                }

                value = value[index];
            }
            else
            {
                // WHY: RFC 7396 replaces the target by the value, and the record has no field that holds it.
                // https://www.rfc-editor.org/rfc/rfc7396#section-2
                return Unheld(refuseUnheld);
            }

            if (value.ValueKind == JsonValueKind.Null)
            {
                return Effect.Removed;
            }
        }

        return Effect.Set;
    }

    private static Effect Unheld(
        bool refuse
    ) => refuse
        ? throw ScimRestRecordShape.Unheld()
        : Effect.Removed;

    /// <summary>The effect of a merge patch on one path of the target.</summary>
    internal enum Effect
    {
        /// <summary>The patch leaves the path as it is.</summary>
        Kept,

        /// <summary>The path no longer has a value after the patch.</summary>
        Removed,

        /// <summary>The path has the read value after the patch.</summary>
        Set,
    }
}
