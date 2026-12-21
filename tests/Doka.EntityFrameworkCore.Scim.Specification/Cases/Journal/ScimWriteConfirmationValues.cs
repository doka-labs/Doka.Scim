namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimWriteConfirmationSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimWriteConfirmationValues
{
    internal const string TagSchema = "urn:example:maria:tags";

    internal static readonly string[] Patch = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    internal static readonly ScimResourceTypeDefinition User = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    TagSchema,
                    "Tags",
                    [new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true)]),
                false),
        ]);

    internal static class Access
    {
        internal static readonly Uri Service = new("https://maria.example/scim");
    }
}
