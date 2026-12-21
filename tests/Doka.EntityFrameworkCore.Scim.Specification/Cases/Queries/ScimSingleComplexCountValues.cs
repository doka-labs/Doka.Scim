namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimSingleComplexCountSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimSingleComplexCountValues
{
    internal static class CountLab
    {
        internal static readonly ScimProvisioningScope Scope = new("qualification", "single-complex", "reader");
    }
}
