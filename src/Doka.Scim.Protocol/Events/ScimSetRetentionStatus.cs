namespace Doka.Scim.Protocol.Events;

/// <summary>Counts stored event data whose lifetime ended and that the next cleanup passes remove.</summary>
/// <remarks>
///     A count that does not return to zero after several passes shows that the cleanup fails or falls behind. Removed
///     data is not counted.
/// </remarks>
/// <param name="Originals">Acknowledged outgoing originals past the recovery window.</param>
/// <param name="OldestOriginalDue">When the oldest of them became due.</param>
/// <param name="ReceivedOriginals">Processed and released incoming originals past the receiver hold.</param>
/// <param name="OldestReceivedOriginalDue">When the oldest of them became due.</param>
/// <param name="Evidence">Closed events whose evidence is past the history lifetime.</param>
/// <param name="OldestEvidenceDue">When the oldest of them became due.</param>
[PublicAPI]
public sealed record ScimSetRetentionStatus(
    int Originals,
    DateTimeOffset? OldestOriginalDue,
    int ReceivedOriginals,
    DateTimeOffset? OldestReceivedOriginalDue,
    int Evidence,
    DateTimeOffset? OldestEvidenceDue
);
