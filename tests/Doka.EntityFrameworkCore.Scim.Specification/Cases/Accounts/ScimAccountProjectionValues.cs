using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAccountProjectionSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimAccountProjectionValues
{
    internal static readonly ScimAccountPolicy OwnedDeletion = new("tenant", "app", 1, "hr", [])
    {
        LinkedTenants = ["partner"],
        DeleteOwnedAccountOnLastSource = true,
    };

    internal static readonly ScimAccountPolicy ResumePolicy =
        new("tenant", "app", 7, "hr", []) { LinkedTenants = ["partner"] };

    internal static readonly ScimResourceTypeDefinition Employee = new(
        "Employee",
        "/Employees",
        ScimIdentitySchemas.User);

    internal static readonly string Enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
}
