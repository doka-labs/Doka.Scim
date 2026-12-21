namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic specification would exist once per server type; the cases share one instance.
internal static class ScimTargetDeliveryValues
{
    internal static readonly ScimProvisioningScope Scope = new("tenant", "idp", "actor");
}
