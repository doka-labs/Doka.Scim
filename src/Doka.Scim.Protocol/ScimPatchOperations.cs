namespace Doka.Scim.Protocol;

/// <summary>The PATCH operations of RFC 7644 section 3.5.2.</summary>
[PublicAPI]
public static class ScimPatchOperations
{
    /// <summary>Adds values to a list. An existing single value is replaced (RFC 7644 section 3.5.2.1).</summary>
    public const string Add = "add";

    /// <summary>Removes the values the path selects. The path is required.</summary>
    public const string Remove = "remove";

    /// <summary>Replaces the values the path selects, or adds them when none exist.</summary>
    public const string Replace = "replace";
}
