using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAccountDeletionSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimAccountDeletionValues
{
    internal static ScimProvisioningScope LeadScope { get; } = new("tenant", "idp", "admin");

    internal static ScimProvisioningScope CsvScope { get; } = new("partner", "csv", "admin");

    internal static ScimAccountIdentity OwnedAccount { get; } = new("1", "original-account");
}
