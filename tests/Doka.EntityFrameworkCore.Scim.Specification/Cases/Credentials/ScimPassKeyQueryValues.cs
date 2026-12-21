namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimPassKeyQuerySpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimPassKeyQueryValues
{
    internal static class PairedDevices
    {
        internal static ScimProvisioningScope Scope { get; } = new("tenant", "network", "device-provisioner");
    }
}
