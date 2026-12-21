namespace Doka.Scim.Protocol.Search;

/// <summary>SCIM pagination protocol selection.</summary>
[PublicAPI]
public enum ScimPaginationMethod
{
    /// <summary>RFC 9865 opaque cursor.</summary>
    Cursor,

    /// <summary>RFC 7644 startIndex.</summary>
    Offset,
}
