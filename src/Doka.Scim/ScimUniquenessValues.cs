namespace Doka.Scim;

/// <summary>The values of the uniqueness characteristic of RFC 7643 section 7.</summary>
[PublicAPI]
public static class ScimUniquenessValues
{
    /// <summary>Values need not be unique.</summary>
    public const string None = "none";

    /// <summary>Values are unique within the service provider.</summary>
    public const string Server = "server";

    /// <summary>Values are globally unique.</summary>
    public const string Global = "global";
}
