namespace Doka.Scim.Protocol.Events;

/// <summary>Why a push attempt ended without an answer from the receiver.</summary>
[PublicAPI]
public enum ScimPushFailure
{
    /// <summary>No byte of the request left the host. The receiver cannot have the event.</summary>
    NotSent = 0,

    /// <summary>The attempt reached its time limit after sending started. The receiver may have the event.</summary>
    Timeout = 1,

    /// <summary>The host canceled the attempt after the request started. The receiver may have the event.</summary>
    Canceled = 2,

    /// <summary>The connection ended before the receiver answered. The receiver may have the event.</summary>
    NoAnswer = 3,
}
