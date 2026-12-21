namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     Host's authoritative evidence for a target-side business effect with the exact message and sequence.
/// </summary>
[PublicAPI]
public sealed record ScimVerifiedTargetEffect(
    string MessageId,
    long Sequence,
    Guid EvidenceId
);
