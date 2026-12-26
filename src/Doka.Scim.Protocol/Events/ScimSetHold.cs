namespace Doka.Scim.Protocol.Events;

/// <summary>Why an open event of a feed cannot be delivered now.</summary>
[PublicAPI]
public enum ScimSetHold
{
    /// <summary>The change has no representation the feed may receive. A correction releases it.</summary>
    BlockedPublication = 0,

    /// <summary>The delivery ended without a further attempt. A proven repair resumes it.</summary>
    StoppedDelivery = 1,

    /// <summary>The event waits for an earlier event or for a prerequisite.</summary>
    Predecessor = 2,
}
