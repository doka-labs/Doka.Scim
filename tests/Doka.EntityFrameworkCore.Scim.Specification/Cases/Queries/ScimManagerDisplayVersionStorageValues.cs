namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimManagerDisplayVersionStorageSpecification would exist once per server type;
// the cases share one instance of each value.
internal static class ScimManagerDisplayVersionStorageValues
{
    internal static readonly ScimResourceTypeDefinition Type = ScimIdentityResourceTypes.User;

    internal static readonly ScimProvisioningScope Scope = new("tenant", "source", "admin");

    internal static readonly ScimProvisioningScope Other = new("tenant", "other", "admin");
}
