namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimBinaryExtensionSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimBinaryExtensionValues
{
    internal const string Schema = "urn:example:params:scim:schemas:extension:2.0:Binary";

    internal static readonly ScimResourceTypeDefinition User = new(
        "User",
        "/Users",
        ScimIdentityResourceTypes.User.BaseSchema,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Schema,
                    "BinaryExtension",
                    [
                        new ScimAttributeDefinition("urlBytes", ScimAttributeType.Binary)
                        {
                            BinaryEncoding = ScimBinaryEncoding.Base64Url,
                        },
                        new ScimAttributeDefinition("standardBytes", ScimAttributeType.Binary),
                    ]),
                false),
        ]);

    internal static readonly ScimProvisioningScope Scope = new("binary-qualification", "source", "client");
}
