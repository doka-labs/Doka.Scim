namespace Doka.Scim.Protocol.Events;

/// <summary>Counts the events of one outgoing feed that the receiver has not acknowledged.</summary>
/// <param name="Waiting">Events that the next push or poll may deliver, once their retry time is reached.</param>
/// <param name="Leased">Events with a push attempt in progress, or whose attempt ended without a result.</param>
/// <param name="Held">Events that wait for an earlier event or for a prerequisite.</param>
/// <param name="Stopped">Events whose delivery ended without a further attempt.</param>
/// <param name="Blocked">Changes without a representation the feed may receive.</param>
/// <param name="Ended">Events an operator ended without an acknowledgment, while their evidence is stored.</param>
/// <param name="OldestAge">The age of the oldest open event, or null when none is open.</param>
[PublicAPI]
public sealed record ScimSetBacklog(
    int Waiting,
    int Leased,
    int Held,
    int Stopped,
    int Blocked,
    int Ended,
    TimeSpan? OldestAge
)
{
    /// <summary>The number of open events. Ended events are not open.</summary>
    public int Open => checked(Waiting + Leased + Held + Stopped + Blocked);
}
