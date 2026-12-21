namespace Doka.Scim;

/// <summary>The pagination methods of RFC 9865.</summary>
[PublicAPI]
public static class ScimPaginationMethods
{
    /// <summary>Cursor-based pagination.</summary>
    public const string Cursor = "cursor";

    /// <summary>Index-based pagination of RFC 7644.</summary>
    public const string Index = "index";
}
