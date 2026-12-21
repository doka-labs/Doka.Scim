namespace Doka.Scim.Protocol.Provisioning;

/// <summary>One field in the form of the channel configuration, qualified by its schema.</summary>
/// <param name="SchemaId">The schema URI of the field.</param>
/// <param name="Path">The field path, or the top-level attribute name when <paramref name="AnyPart" /> is set.</param>
/// <param name="AnyPart">Whether the field stands for any part of the attribute, because the change is known only
/// by its attribute.</param>
internal readonly record struct ScimChannelField(
    string SchemaId,
    string Path,
    bool AnyPart = false
)
{
    /// <summary>
    ///     Reads a changed path of the journal, a base attribute path or a schema URI and a local path, as any part of
    ///     its top-level attribute.
    /// </summary>
    /// <remarks>
    ///     A journal path names neither the type value of a list element nor always the sub-attribute, so the field
    ///     covers the whole attribute; a channel that may read any part of it receives the change.
    /// </remarks>
    internal static ScimChannelField FromJournalPath(
        ScimResourceTypeDefinition type,
        string path
    )
    {
        var separator = path.LastIndexOf(':');
        var (schema, local) = separator < 0
            ? (type.BaseSchema.Id, path)
            : (path[..separator], path[(separator + 1)..]);

        var dot = local.IndexOf('.', StringComparison.Ordinal);

        return new ScimChannelField(
            schema,
            dot < 0
                ? local
                : local[..dot],
            true);
    }
}
