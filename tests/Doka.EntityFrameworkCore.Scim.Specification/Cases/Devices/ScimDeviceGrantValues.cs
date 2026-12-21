namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimDeviceGrantSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimDeviceGrantValues
{
    internal static readonly ScimProvisioningScope Owner = new("tenant", "idp", "owner");

    internal static readonly ScimProvisioningScope Admin = new("tenant", "idp", "admin");

    internal static readonly ScimProvisioningScope Peer = new("tenant", "idp", "peer");

    internal static readonly ScimDeviceCreatorDecision Retirement = new(
        "owner",
        "stable-1",
        0,
        4,
        true,
        "retired",
        "v4");

    internal static class Shared
    {
        internal static readonly string[] Bulk = ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"];

        internal static readonly Uri Base = new("https://scim.example/scim/");
    }
}
