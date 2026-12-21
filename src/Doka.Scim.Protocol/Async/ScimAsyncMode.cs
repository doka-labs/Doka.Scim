namespace Doka.Scim.Protocol.Async;

/// <summary>Asynchronous response choice advertised for an eligible host binding.</summary>
[PublicAPI]
public enum ScimAsyncMode
{
    /// <summary>Execute asynchronously on client request.</summary>
    Request,

    /// <summary>Allow a server-selected asynchronous response after its configured waiting interval.</summary>
    LongRunning,

    /// <summary>Complete new requests synchronously.</summary>
    None,
}
