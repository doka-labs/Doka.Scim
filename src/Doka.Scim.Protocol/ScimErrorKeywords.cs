namespace Doka.Scim.Protocol;

/// <summary>
///     The SCIM detail error keywords for <see cref="ScimProtocolException.ScimType" />, from RFC 7644 Table 9 and
///     RFC 9865 Table 3.
/// </summary>
[PublicAPI]
public static class ScimErrorKeywords
{
    /// <summary>The filter syntax was invalid, or the filter cannot be applied.</summary>
    public const string InvalidFilter = "invalidFilter";

    /// <summary>The filter yields more results than the service provider is willing to calculate or process.</summary>
    public const string TooMany = "tooMany";

    /// <summary>One or more attribute values are already in use or are reserved.</summary>
    public const string Uniqueness = "uniqueness";

    /// <summary>The modification does not fit the target attribute's mutability or current state.</summary>
    public const string Mutability = "mutability";

    /// <summary>The request body structure was invalid or did not conform to the request schema.</summary>
    public const string InvalidSyntax = "invalidSyntax";

    /// <summary>The PATCH path was invalid or malformed.</summary>
    public const string InvalidPath = "invalidPath";

    /// <summary>The PATCH path did not yield an attribute or value that could be operated on.</summary>
    public const string NoTarget = "noTarget";

    /// <summary>A required value was missing, or a value does not fit the operation, type or schema.</summary>
    public const string InvalidValue = "invalidValue";

    /// <summary>The requested SCIM protocol version is not supported.</summary>
    public const string InvalidVers = "invalidVers";

    /// <summary>The request passed sensitive information in the request URI.</summary>
    public const string Sensitive = "sensitive";

    /// <summary>The pagination cursor is invalid.</summary>
    public const string InvalidCursor = "invalidCursor";

    /// <summary>The pagination cursor has expired.</summary>
    public const string ExpiredCursor = "expiredCursor";

    /// <summary>The count does not fit the page size limits or the count of the initial query.</summary>
    public const string InvalidCount = "invalidCount";
}
