namespace Doka.Scim.Protocol.Discovery;

/// <summary>The shape of the answer to one discovery read.</summary>
internal enum ScimDiscoveryAnswer
{
    /// <summary>The method is not a read; the channel answers with the allowed methods.</summary>
    Methods,

    /// <summary>The document the caller may read.</summary>
    Document,

    /// <summary>The confirmation that the client's copy is current.</summary>
    NotModified,
}
