namespace Doka.Scim.Protocol;

/// <summary>The sort orders of RFC 7644 section 3.4.2.3.</summary>
[PublicAPI]
public static class ScimSortOrders
{
    /// <summary>Smallest value first.</summary>
    public const string Ascending = "ascending";

    /// <summary>Largest value first.</summary>
    public const string Descending = "descending";
}
