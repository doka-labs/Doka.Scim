namespace Doka.Scim.Protocol.Delivery;

/// <summary>Authorized observation of an application target operation. No released values are exposed.</summary>
[PublicAPI]
public sealed record ScimTargetDeliveryStatus(
    ScimTargetOperation Operation,
    string State,
    int Attempts,
    string? Reason,
    DateTimeOffset? FirstAttempt,
    DateTimeOffset? Completion,
    bool PayloadAvailable,
    bool BlockedByPredecessor,
    bool OutcomeUncertain,
    string? RecoveryId,
    string? IncidentId,
    string? RecoveryObstacle = null,
    int RecoveryAttempts = 0
)
{
    /// <summary>Identifier of the durable target proof available to this authorized observer.</summary>
    public string? EvidenceId { get; init; }

    /// <summary>
    ///     Stored states of this message in their order, from staging to its latest state. They are removed with the
    ///     message.
    /// </summary>
    public IReadOnlyList<ScimDeliveryTransition> Transitions { get; init; } = [];
}
