namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimGenerationAdvanceSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimGenerationAdvanceValues
{
    internal static readonly ScimProvisioningScope Scope = new("unbound-qualification", "source", "admin");
}
