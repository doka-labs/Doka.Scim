namespace Doka.Scim.Protocol.Events;

/// <summary>
///     References the host's durable processing result and optional evidence that the original can safely expire.
/// </summary>
[PublicAPI]
public sealed record ScimSetProcessingProof(
    string ResultRevision,
    string? OriginalReleaseEvidence = null
);
