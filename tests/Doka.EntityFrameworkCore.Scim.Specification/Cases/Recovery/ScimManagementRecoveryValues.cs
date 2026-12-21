namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimManagementRecoverySpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimManagementRecoveryValues
{
    internal static readonly ScimResumeTarget Replacement = CreateTarget("same") with
    {
        Action = ScimResumeAction.ProvisionReplacement,
        PreviousIncarnation = "old",
    };

    internal static readonly ScimResumeIntent SharedIntent = new(Guid.NewGuid(), "restore", [Replacement]);

    internal static ScimResumeTarget CreateTarget(
        string key
    ) => new(
        "account",
        "app",
        key,
        "incarnation-A",
        "reconcile",
        3,
        5,
        "generation-4");
}
