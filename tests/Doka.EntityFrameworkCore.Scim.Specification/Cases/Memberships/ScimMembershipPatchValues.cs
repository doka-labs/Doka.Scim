namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimMembershipPatchSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimMembershipPatchValues
{
    internal static readonly ScimProvisioningScope Directory = new("tenant", "source", "directory");

    internal static readonly ScimResourceTypeDefinition Groups = ScimIdentityResourceTypes.Group;

    internal static readonly ScimResourceTypeDefinition Users = ScimIdentityResourceTypes.User;
}
