namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     The records of one resource kind in the files of a file channel: the customer format, the key field and the
///     SCIM attribute the key resolves through.
/// </summary>
[PublicAPI]
public sealed class ScimFileResource
{
    private static readonly ScimFilterPath s_externalId = new(null, ScimAttributeNames.ExternalId, null);

    /// <summary>Binds a customer format to a SCIM User or Group type and names the key of its records.</summary>
    /// <param name="map">The mapping between the customer format and the SCIM resource; it cannot map
    /// <c>externalId</c>.</param>
    /// <param name="keyField">The customer path of the key field, as exact property segments.</param>
    /// <param name="keyAttribute">
    ///     The writable single-valued text attribute the key resolves through, or null for <c>externalId</c>. A main
    ///     source keys its records by <c>externalId</c>; an extra source may name any such attribute, also of an
    ///     extension or custom schema.
    /// </param>
    /// <param name="memberKeysField">
    ///     The customer path of a Group's list of member keys, which resolve through the key of the users; null when
    ///     the format carries no members.
    /// </param>
    /// <exception cref="ArgumentException">
    ///     The map writes <c>externalId</c>, the key attribute does not qualify, or a User format names member keys.
    /// </exception>
    public ScimFileResource(
        ScimImportMap map,
        IEnumerable<string> keyField,
        ScimFilterPath? keyAttribute = null,
        IEnumerable<string>? memberKeysField = null
    )
    {
        ArgumentNullException.ThrowIfNull(map);

        // WHY: A main source sets externalId from the key of the record, and an extra source never sets it, so a
        // map that wrote externalId could give a resource a key that no record carries.
        if (map.MapsBaseAttribute(ScimAttributeNames.ExternalId))
        {
            throw new ArgumentException("A file record cannot map externalId.", nameof(map));
        }

        Map = map;
        KeyField = ScimImportPath.Bind(keyField, nameof(keyField));
        KeyAttribute = keyAttribute ?? s_externalId;
        Key = ScimChannelKey.Resolve(map.Type, KeyAttribute, nameof(keyAttribute));
        MemberKeysField = ScimImportPath.BindMemberKeys(map.Type, memberKeysField, nameof(memberKeysField));
    }

    /// <summary>Gets the mapping between the customer format and the SCIM resource.</summary>
    public ScimImportMap Map { get; }

    /// <summary>Gets the SCIM resource type of the records.</summary>
    public ScimResourceTypeDefinition Type => Map.Type;

    /// <summary>Gets the customer path of the key field.</summary>
    public ImmutableArray<string> KeyField { get; }

    /// <summary>Gets the SCIM attribute the key resolves through.</summary>
    public ScimFilterPath KeyAttribute { get; }

    /// <summary>Gets the customer path of the member keys of a Group, or an empty path when there is none.</summary>
    public ImmutableArray<string> MemberKeysField { get; }

    /// <summary>Gets the key attribute as resolved against the resource type.</summary>
    internal ScimChannelKey Key { get; }

    /// <summary>
    ///     Gets whether a record of the format can name the field, through its map or through its member keys.
    /// </summary>
    internal bool Names(
        ScimChannelField field
    ) => Map.Covers(field)
        || (!MemberKeysField.IsEmpty
            && field.SchemaId == Type.BaseSchema.Id
            && ScimChannelElements.AttributePath(field.Path) == ScimAttributeNames.Members);
}
