namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimFilterEquivalenceSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimFilterEquivalenceValues
{
    internal static ScimProvisioningScope Client { get; } = new("tenant", "source", "client");
}
