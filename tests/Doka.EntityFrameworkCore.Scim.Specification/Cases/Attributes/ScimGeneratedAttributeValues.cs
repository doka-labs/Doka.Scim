namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimGeneratedAttributeSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimGeneratedAttributeValues
{
    internal static readonly ScimResourceTypeDefinition Asset = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:Asset",
            "Asset",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition(
                    "assignedKey",
                    ScimAttributeType.Text,
                    required: true,
                    mutability: ScimMutability.ReadOnly,
                    returned: ScimReturned.Always,
                    uniqueness: ScimUniqueness.Server),
            ]));

    internal static readonly ScimProvisioningScope Directory = new("tenant", "directory", "client");

    internal static readonly ScimProvisioningScope Separate = new("tenant", "other", "client");

    internal static readonly ScimProvisioningScope OtherTenant = new("other-tenant", "directory", "client");
}
