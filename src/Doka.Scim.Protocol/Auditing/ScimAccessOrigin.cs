namespace Doka.Scim.Protocol.Auditing;

/// <summary>Where the provider observed an access.</summary>
[PublicAPI]
public enum ScimAccessOrigin
{
    /// <summary>A request to a mapped endpoint.</summary>
    Request = 0,

    /// <summary>A security event token that the provider pushed to a receiver, or a poll it sent to a source.</summary>
    Delivery = 1,

    /// <summary>One SCIM operation of a file channel run.</summary>
    File = 2,

    /// <summary>A call of the host to the resource service or to the identity search inside its own process.</summary>
    Local = 3,
}
