namespace Doka.Scim;

/// <summary>Maps the attribute type to its interoperable SCIM representation.</summary>
[PublicAPI]
public static class ScimAttributeTypeExtensions
{
    /// <summary>Extends a SCIM attribute type with its wire representation.</summary>
    /// <param name="type">The attribute type to map.</param>
    extension(
        ScimAttributeType type
    )
    {
        /// <summary>Returns the canonical RFC 7643 type keyword used by schema discovery.</summary>
        public string GetWireName() => type switch
        {
            ScimAttributeType.Text => ScimAttributeTypes.String,
            ScimAttributeType.Boolean => ScimAttributeTypes.Boolean,
            ScimAttributeType.FractionalNumber => ScimAttributeTypes.Decimal,
            ScimAttributeType.WholeNumber => ScimAttributeTypes.Integer,
            ScimAttributeType.DateTime => ScimAttributeTypes.DateTime,
            ScimAttributeType.Binary => ScimAttributeTypes.Binary,
            ScimAttributeType.Reference => ScimAttributeTypes.Reference,
            ScimAttributeType.Complex => ScimAttributeTypes.Complex,
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
    }
}
