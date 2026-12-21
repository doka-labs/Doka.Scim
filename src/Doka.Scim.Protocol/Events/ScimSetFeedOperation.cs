namespace Doka.Scim.Protocol.Events;

/// <summary>Permitted operation on a configured per-recipient SET feed.</summary>
[PublicAPI]
public enum ScimSetFeedOperation
{
    /// <summary>Receive a push delivery.</summary>
    Receive,

    /// <summary>Apply a durably received and reverified event under its application mapping.</summary>
    Process,

    /// <summary>Poll or acknowledge a publisher's transmissions.</summary>
    Poll,

    /// <summary>Stage authorized outgoing event content.</summary>
    Publish,

    /// <summary>Deliver staged outgoing events to the trusted push endpoint.</summary>
    Transmit,

    /// <summary>Collect remote events from the trusted poll endpoint.</summary>
    Collect,

    /// <summary>
    ///     Authorize a verified end of an individual publisher obligation under its versioned recipient contract.
    /// </summary>
    Terminate,

    /// <summary>Read protected original content for named recovery.</summary>
    Recover,
}
