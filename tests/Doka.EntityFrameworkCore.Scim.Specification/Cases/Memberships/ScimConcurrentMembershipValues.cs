namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimConcurrentMembershipSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimConcurrentMembershipValues
{
    internal static readonly Dictionary<bool, (long Group, long Deletion, int Changes, int Adds)> AfterDeletion = new()
    {
        [true] = (3, 3, 4, 1),
        [false] = (1, 2, 1, 0),
    };

    internal static class DeleteMemberLab
    {
        internal static readonly ScimProvisioningScope Scope = new("parallel-groups", "delete-member", "directory");
    }

    internal static class DiamondLab
    {
        internal static readonly ScimProvisioningScope Scope = new("parallel-groups", "delete-branches", "directory");

        internal static readonly ScimResourceTypeDefinition Groups = ScimIdentityResourceTypes.Group;
    }

    internal static class OneGroupLab
    {
        internal static readonly Dictionary<bool, string> Sources = new()
        {
            [true] = "conditional",
            [false] = "unconditional",
        };
    }

    internal static class SharedUserLab
    {
        internal static readonly ScimResourceTypeDefinition Groups = ScimIdentityResourceTypes.Group;
    }

    internal static class InventoryLab
    {
        internal static readonly Dictionary<bool, ScimProvisioningScope[]> Scopes = new()
        {
            [false] =
            [
                new ScimProvisioningScope("parallel-sources", "directory", "client"),
                new ScimProvisioningScope("parallel-sources", "supplement", "client"),
            ],
            [true] =
            [
                new ScimProvisioningScope("parallel-tenant-a", "directory", "client"),
                new ScimProvisioningScope("parallel-tenant-b", "directory", "client"),
            ],
        };
    }
}
