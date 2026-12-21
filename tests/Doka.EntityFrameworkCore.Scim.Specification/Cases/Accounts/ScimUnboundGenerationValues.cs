using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimUnboundGenerationSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimUnboundGenerationValues
{
    internal static ScimProvisioningScope IdpScope { get; } = new("tenant", "idp", "admin");

    internal static class EmployeeCatalog
    {
        internal static readonly ScimResourceTypeDefinition Employee = new(
            "Employee",
            "/Employees",
            ScimIdentitySchemas.User);

        internal static ScimAccountIdentity Identity { get; } = new("local", "incarnation");

        internal static ScimProvisioningScope Scope { get; } = new(
            "tenant",
            "staff",
            "admin",
            referenceTypes: [Employee]);

        internal static ScimProvisioningScope StandardScope { get; } = new("tenant", "staff", "admin");
    }

    internal static class UnboundRun
    {
        internal static ScimAccountIdentity Identity { get; } = new("local", "incarnation");
    }
}
