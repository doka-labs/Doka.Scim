namespace Doka.Scim.Protocol.Events;

/// <summary>
///     A versioned, explicit policy for ending an original delivery obligation without an acknowledgment.
/// </summary>
[PublicAPI]
public sealed record ScimSetTermination(
    string EventId,
    string DecisionRevision,
    string Evidence,
    string RecoveryPolicy,
    TimeSpan? AcceptedLossAfter = null
);
