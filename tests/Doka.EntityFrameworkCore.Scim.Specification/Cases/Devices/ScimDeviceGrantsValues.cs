namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimDeviceGrantsSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimDeviceGrantsValues
{
    internal static class DelegatedDevice
    {
        internal static ScimProvisioningScope Owner { get; } = new("tenant", "idp", "owner");

        internal static ScimProvisioningScope Peer { get; } = new("tenant", "idp", "peer");

        internal static ScimProvisioningScope KnownOnly { get; } =
            new("tenant", "idp", "peer", discloseObjectDenial: true);
    }
}
