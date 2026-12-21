namespace Doka.Scim.Protocol.Events;

/// <summary>Confirms shutdown of one physical sender under authenticated installation-specific evidence.</summary>
[PublicAPI]
public delegate Task<bool> ScimPushStopProof(
    ScimSetFeed feed,
    string eventId,
    string lease,
    CancellationToken cancellationToken
);
