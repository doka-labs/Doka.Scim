namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The desired status an account takes in a new generation, its origin and an optional handover.</summary>
internal sealed record ScimGenerationStatus(
    bool? Desired,
    ScimAccountStatusOrigin Origin,
    long? SourceRevision,
    long RuleGeneration,
    bool? Handover,
    bool Managed
)
{
    internal void ApplyTo(
        ScimAccountRecord account
    )
    {
        account.Desired = Desired;
        account.DesiredOrigin = Origin;
        account.DesiredSourceRevision = SourceRevision;
        account.DesiredGeneration = RuleGeneration;
        account.StatusManaged = Managed;
    }
}
