namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Outcome of staging or checking one effect. OperationId identifies the scoped individual target decision within
///     the parent administrative operation.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimResumeResult(
    ScimResumeState State,
    Guid OperationId,
    string Incarnation,
    long DecisionRevision,
    long TargetRevision,
    Guid? Evidence,
    string? Blocker = null
);
