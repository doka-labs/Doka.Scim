namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimManagerDisplaySortSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimManagerDisplaySortValues
{
    internal static class ManagerCatalog
    {
        internal static readonly ScimProvisioningScope Scope = new("tenant", "source", "admin");

        internal static readonly string Enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
    }
}
