namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Identifies occupied work for privileged recovery after an instance disappears.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimOutstandingPermit(
    Guid Id,
    Guid Owner,
    DateTimeOffset AcquiredAt
)
{
    /// <summary>What the permit covers.</summary>
    public ScimAdmissionUse Use { get; init; }
}
