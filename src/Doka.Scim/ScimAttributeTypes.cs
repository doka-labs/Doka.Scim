namespace Doka.Scim;

/// <summary>The attribute data types of RFC 7643 section 2.3.</summary>
[PublicAPI]
public static class ScimAttributeTypes
{
    /// <summary>A sequence of characters.</summary>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "The name spells the attribute type of RFC 7643 section 2.3.")]
    public const string String = "string";

    /// <summary>True or false.</summary>
    public const string Boolean = "boolean";

    /// <summary>A real number with a fractional part.</summary>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "The name spells the attribute type of RFC 7643 section 2.3.")]
    public const string Decimal = "decimal";

    /// <summary>A whole number.</summary>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "The name spells the attribute type of RFC 7643 section 2.3.")]
    public const string Integer = "integer";

    /// <summary>A point in time.</summary>
    public const string DateTime = "dateTime";

    /// <summary>Base64-encoded binary data.</summary>
    public const string Binary = "binary";

    /// <summary>A URI of a resource.</summary>
    public const string Reference = "reference";

    /// <summary>A set of sub-attributes.</summary>
    public const string Complex = "complex";
}
