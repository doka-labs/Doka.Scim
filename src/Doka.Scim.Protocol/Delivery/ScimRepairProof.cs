namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     Proven recovery outcome issued after the recipient fences earlier operations and verifies the effective
///     business state.
/// </summary>
[PublicAPI]
public sealed record ScimRepairProof(
    string RecoveryId,
    long ThroughSequence,
    string PolicyRevision,
    Guid TargetIncarnation,
    Guid EvidenceId,
    ScimRepairMethod Method,
    long? AppliedResourceRevision,
    bool TargetExists
);
