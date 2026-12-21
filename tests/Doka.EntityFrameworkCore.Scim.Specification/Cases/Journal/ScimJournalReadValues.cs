namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimJournalReadSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimJournalReadValues
{
    internal static class JournalHistory
    {
        internal static ScimProvisioningScope Scope { get; } = new("tenant", "idp", "auditor");
    }
}
