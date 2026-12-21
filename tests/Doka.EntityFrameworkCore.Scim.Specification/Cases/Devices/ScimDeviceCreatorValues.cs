namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimDeviceCreatorSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimDeviceCreatorValues
{
    internal static ScimProvisioningScope Owner { get; } = new("tenant", "idp", "owner");

    internal static ScimProvisioningScope Admin { get; } = new("tenant", "idp", "admin");

    internal static ScimProvisioningScope Peer { get; } = new("tenant", "idp", "peer");

    internal static class FreshScopes
    {
        internal static ScimDeviceCreatorDecision Decision { get; } = new(
            "owner",
            "stable",
            0,
            1,
            true,
            "retired",
            "v2");

        internal static ScimDeviceCreatorDecision Correction { get; } = Decision with
        {
            ExpectedRevision = 1,
            Revision = 2,
            PermanentlyRetired = false,
            Evidence = "corrected",
        };
    }

    internal static class Retirement
    {
        internal static ScimProvisioningScope Other { get; } = new("tenant", "idp", "other");
    }
}
