namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     Explicit administrative projection revision and target identity, independent of SCIM resource revisions.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimTargetResumeMarker(
    Guid OperationId,
    string DecisionKey,
    Guid Incarnation,
    long DecisionRevision,
    long TargetRevision
);
