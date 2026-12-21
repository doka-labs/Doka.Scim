namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimSharedTransactionSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimSharedTransactionValues
{
    internal static readonly ScimProvisioningScope EmailSource = new("tenant", "source", "admin");

    internal static class ManagerDisplay
    {
        internal static readonly ScimProvisioningScope Source =
            new ScimProvisioningScope("tenant", "hr", "actor").WithManagerDisplayAccess((_, _, _)
                => Task.FromResult(true));
    }
}
