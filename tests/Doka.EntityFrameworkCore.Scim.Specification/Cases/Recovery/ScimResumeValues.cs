namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimResumeSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimResumeValues
{
    internal static readonly ScimProvisioningScope Scope = new("tenant", "source", "admin");

    internal static readonly ScimResumeTarget Target = new(
        "projection",
        "app",
        "account",
        "birth",
        "reconcile",
        1,
        1,
        "v2");

    internal static readonly ScimResumeIntent Intent = new(
        Guid.Parse("0f4d3c2b-1a09-4877-8665-544332211000"),
        "operator-correction",
        [Target]);
}
