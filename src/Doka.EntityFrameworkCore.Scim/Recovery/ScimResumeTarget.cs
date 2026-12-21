namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     One expressly authorized administrative correction. Configuration names a currently available policy
///     generation.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimResumeTarget(
    string Area,
    string Target,
    string ObjectKey,
    string Incarnation,
    string Decision,
    long DecisionRevision,
    long TargetRevision,
    string Configuration
)
{
    /// <summary>
    ///     Ordinary resumption, separately authorized host remediation, or actual provision of a new target.
    /// </summary>
    public ScimResumeAction Action { get; init; }

    /// <summary>
    ///     Prior target incarnation when provisioning a replacement following a proven irreversible effect.
    /// </summary>
    public string? PreviousIncarnation { get; init; }
}
