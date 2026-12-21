namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimJournalRetentionSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimJournalRetentionValues
{
    internal static class RetentionHost
    {
        internal static ScimProvisioningScope Current { get; } = new("tenant", "idp", "auditor");

        internal static ScimProvisioningScope Longer { get; } = new("tenant", "csv", "auditor");
    }
}
