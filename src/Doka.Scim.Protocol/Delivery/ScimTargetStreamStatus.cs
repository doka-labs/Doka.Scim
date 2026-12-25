namespace Doka.Scim.Protocol.Delivery;

/// <summary>The last delivery state one target confirmed for one object.</summary>
/// <remarks>The state outlives the message history, so it answers after the messages were cleaned.</remarks>
/// <param name="Stream">The object and its target.</param>
/// <param name="LastSequence">The sequence of the newest delivery staged for the target.</param>
/// <param name="ConfirmedSequence">The sequence of the newest delivery the target confirmed, or 0.</param>
/// <param name="ConfirmedRevision">The resource revision of the newest confirmed delivery, or 0.</param>
/// <param name="Deleted">Whether the newest confirmed delivery removed the object.</param>
/// <param name="RecoveryId">The open recovery that holds the deliveries, or null.</param>
[PublicAPI]
public sealed record ScimTargetStreamStatus(
    ScimTargetStreamKey Stream,
    long LastSequence,
    long ConfirmedSequence,
    long ConfirmedRevision,
    bool Deleted,
    string? RecoveryId
);
