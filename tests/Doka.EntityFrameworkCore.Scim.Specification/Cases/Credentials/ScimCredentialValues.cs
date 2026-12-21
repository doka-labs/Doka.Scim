namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCredentialSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimCredentialValues
{
    internal static ScimProvisioningScope OktaScope { get; } = new("tenant", "Okta source", "actor");

    internal static class CredentialRig
    {
        internal static ScimProvisioningScope Other { get; } = new("tenant", "other", "actor");
    }
}
