namespace Doka.Scim;

/// <summary>The values of the returned characteristic of RFC 7643 section 7.</summary>
[PublicAPI]
public static class ScimReturnedValues
{
    /// <summary>The attribute is always returned.</summary>
    public const string Always = "always";

    /// <summary>The attribute is never returned.</summary>
    public const string Never = "never";

    /// <summary>The attribute is returned unless the request excludes it.</summary>
    public const string Default = "default";

    /// <summary>The attribute is returned only when the request names it.</summary>
    public const string Request = "request";
}
