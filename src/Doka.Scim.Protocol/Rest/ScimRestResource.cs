namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     One resource collection of a REST channel: the customer format of its records, the customer key field and
///     the SCIM attribute that key resolves through.
/// </summary>
[PublicAPI]
public sealed class ScimRestResource
{
    /// <summary>Binds a customer format to a SCIM User or Group type and names the key of its records.</summary>
    /// <param name="map">The mapping between the customer format and the SCIM resource.</param>
    /// <param name="keyField">The customer path of the key field, as exact property segments.</param>
    /// <param name="keyAttribute">The writable single-valued text attribute the key resolves through.</param>
    /// <param name="memberKeysField">
    ///     The customer path of a Group's list of member keys, which resolve through the key of the users; null when
    ///     the format carries no members.
    /// </param>
    public ScimRestResource(
        ScimImportMap map,
        IEnumerable<string> keyField,
        ScimFilterPath keyAttribute,
        IEnumerable<string>? memberKeysField = null
    )
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(keyAttribute);
        Map = map;
        KeyField = ScimImportPath.Bind(keyField, nameof(keyField));
        KeyAttribute = keyAttribute;
        var type = map.Type;
        Key = ScimChannelKey.Resolve(type, keyAttribute, nameof(keyAttribute));
        if (memberKeysField is null)
        {
            return;
        }

        if (type.BaseSchema.Id != ScimIdentitySchemas.Group.Id)
        {
            throw new ArgumentException("Only a Group format can carry member keys.", nameof(memberKeysField));
        }

        MemberKeysField = ScimImportPath.Bind(memberKeysField, nameof(memberKeysField));
    }

    /// <summary>Gets the mapping between the customer format and the SCIM resource.</summary>
    public ScimImportMap Map { get; }

    /// <summary>Gets the SCIM resource type of the collection.</summary>
    public ScimResourceTypeDefinition Type => Map.Type;

    /// <summary>Gets the customer path of the key field.</summary>
    public ImmutableArray<string> KeyField { get; }

    /// <summary>Gets the SCIM attribute the key resolves through.</summary>
    public ScimFilterPath KeyAttribute { get; }

    /// <summary>Gets the customer path of the member keys of a Group, or an empty path when there is none.</summary>
    public ImmutableArray<string> MemberKeysField { get; } = [];

    /// <summary>Gets the SCIM attribute the key resolves through, as resolved against the resource type.</summary>
    internal ScimChannelKey Key { get; }

    /// <summary>Gets the paths of the records of the collection, which refuse a value no mapped field holds.</summary>
    internal ScimRestRecordShape Shape => field ??= ScimRestRecordShape.For(this);
}
