namespace Doka.Scim.Protocol.Search;

/// <summary>The shape of the answer to one search.</summary>
internal enum ScimSearchOperationAnswer
{
    /// <summary>A released list response.</summary>
    Page,

    /// <summary>A request condition confirmed that the client's copy is current; the answer has no body.</summary>
    NotModified,
}
