namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Immutable completion and scoped diagnostic metadata. Original token and resource values are excluded.
/// </summary>
[PublicAPI]
public sealed record ScimSetEvidence(
    string Id,
    bool Incoming,
    string? SubjectUri,
    string? Transaction,
    DateTimeOffset Accepted,
    DateTimeOffset? Acknowledged,
    DateTimeOffset? Processed,
    string? ResultRevision,
    DateTimeOffset? Releasable,
    bool OriginalPresent,
    int Attempts,
    ScimPushResult? PushOutcome,
    DateTimeOffset? Ended,
    DateTimeOffset? LateAcknowledged,
    string? TerminationRevision
);
