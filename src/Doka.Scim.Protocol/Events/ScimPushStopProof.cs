namespace Doka.Scim.Protocol.Events;

/// <summary>Confirms shutdown of one physical sender under authenticated installation-specific evidence.</summary>
/// <remarks>
///     It decides inside the store unit and only reads: when a concurrent unit ends that unit before its commit, the
///     unit runs again and asks once more.
/// </remarks>
[PublicAPI]
public delegate Task<bool> ScimPushStopProof(
    ScimSetFeed feed,
    string eventId,
    string lease,
    CancellationToken cancellationToken
);
