namespace Doka.Scim.Protocol.Events;

/// <summary>Observable transport result for the specific physical attempt.</summary>
[PublicAPI]
public enum ScimPushResult
{
    /// <summary>Peer returned an empty HTTP 202.</summary>
    Confirmed,

    /// <summary>Transient failure for which retransmission is safe.</summary>
    Transient,

    /// <summary>Delivery may have succeeded but no valid acknowledgment was obtained.</summary>
    Unknown,

    /// <summary>Retrying the same event cannot resolve this failure without a correction.</summary>
    Blocked,
}
