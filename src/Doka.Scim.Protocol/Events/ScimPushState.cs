namespace Doka.Scim.Protocol.Events;

/// <summary>Scoped attempt diagnostics without original security event content or credentials.</summary>
[PublicAPI]
public sealed record ScimPushState(
    string Id,
    string? ActiveLease,
    int Attempts,
    DateTimeOffset? Started,
    DateTimeOffset? Deadline,
    DateTimeOffset? FailedAt,
    DateTimeOffset? RetryAfter,
    TimeSpan? Window,
    TimeSpan? Jitter,
    DateTimeOffset? Next,
    ScimPushResult? Outcome,
    bool Blocked,
    DateTimeOffset? Acknowledged,
    string? PolicyRevision
)
{
    /// <summary>Durable diagnostic for the last observed malformed Retry-After value.</summary>
    public bool InvalidRetryAfter { get; init; }

    /// <summary>
    ///     Why the last attempt ended without an answer. Null when the receiver answered, and after the recovery of an
    ///     attempt whose host stopped.
    /// </summary>
    public ScimPushFailure? Failure { get; init; }

    /// <summary>Whether this delivery still lacks an ordering or predecessor proof.</summary>
    public bool WaitingForPrerequisite { get; init; }
}
