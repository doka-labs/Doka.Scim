namespace Doka.Scim.Protocol.Events;

/// <summary>One open event of a feed that cannot be delivered now, without its content.</summary>
/// <param name="Id">The event identifier; a blocked publication has none and names its transaction.</param>
/// <param name="Transaction">The transaction that published the event, if the event names one.</param>
/// <param name="SubjectUri">The subject of the event, or null for an event about the whole feed.</param>
/// <param name="Created">When the event was published.</param>
/// <param name="Order">The position of the event in the feed. It continues a listing.</param>
/// <param name="Hold">Why the event cannot be delivered now.</param>
/// <param name="Reason">The reason a blocked publication was stored with.</param>
/// <param name="Attempts">The number of push attempts so far.</param>
/// <param name="Outcome">The result of the last push attempt.</param>
/// <param name="Followers">The open events behind this one that wait for it because of the feed order.</param>
[PublicAPI]
public sealed record ScimSetHeldEvent(
    string Id,
    string? Transaction,
    string? SubjectUri,
    DateTimeOffset Created,
    long Order,
    ScimSetHold Hold,
    string? Reason,
    int Attempts,
    ScimPushResult? Outcome,
    int Followers
);
