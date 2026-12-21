namespace Doka.Scim;

/// <summary>The data type of a SCIM attribute.</summary>
[PublicAPI]
public enum ScimAttributeType
{
    /// <summary>Unicode text.</summary>
    Text,

    /// <summary>A Boolean literal.</summary>
    Boolean,

    /// <summary>A decimal number.</summary>
    FractionalNumber,

    /// <summary>A whole number.</summary>
    WholeNumber,

    /// <summary>An XML Schema date and time.</summary>
    DateTime,

    /// <summary>Octets represented as an encoded string.</summary>
    Binary,

    /// <summary>A reference URI.</summary>
    Reference,

    /// <summary>An object with declared sub-attributes.</summary>
    Complex,
}
