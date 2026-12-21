namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimHostSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimHostValues
{
    internal static readonly ScimProvisioningScope HostScope = new("tenant", "idp", "provisioner");
}
