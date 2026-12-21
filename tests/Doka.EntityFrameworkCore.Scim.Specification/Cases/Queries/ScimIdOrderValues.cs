namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimIdOrderSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimIdOrderValues
{
    internal static class IdOrderLab
    {
        internal static readonly ScimProvisioningScope Scope = new("id-order-qualification", "source", "test");
    }
}
