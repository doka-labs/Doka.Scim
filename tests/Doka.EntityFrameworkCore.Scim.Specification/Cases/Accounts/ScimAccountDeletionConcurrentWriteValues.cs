using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAccountDeletionConcurrentWriteSpecification would exist once per server type;
// the cases share one instance of each value.
internal static class ScimAccountDeletionConcurrentWriteValues
{
    internal static readonly ScimAccountPolicy LastSourcePolicy =
        new("tenant", "app", 1, "idp", [])
        {
            LinkedTenants = ["partner"],
            DeleteOwnedAccountOnLastSource = true,
        };
}
