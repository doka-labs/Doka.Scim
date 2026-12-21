namespace Doka.Scim.Protocol;

/// <summary>The PATCH operations of RFC 7644 section 3.5.2.</summary>
[PublicAPI]
public static class ScimPatchOperations
{
    /// <summary>Adds a value.</summary>
    public const string Add = "add";

    /// <summary>Removes a value.</summary>
    public const string Remove = "remove";

    /// <summary>Replaces a value.</summary>
    public const string Replace = "replace";
}
