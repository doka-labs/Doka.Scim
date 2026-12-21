namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAccountProjectionHostSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimAccountProjectionHostValues
{
    internal static class Managers
    {
        internal static readonly Uri Root = new("https://scim.example/scim/v2/");

        internal static ScimProvisioningScope East { get; } = new(
            "tenant",
            "owner",
            "admin",
            serviceBase: Root,
            referenceTypes: [ScimIdentityResourceTypes.User]);

        internal static ScimProvisioningScope West { get; } = new(
            "tenant",
            "other",
            "admin",
            serviceBase: Root,
            referenceTypes: [ScimIdentityResourceTypes.User]);
    }

    internal static class Leader
    {
        internal static ScimProvisioningScope Lead { get; } = new("tenant", "owner", "admin");

        internal static ScimProvisioningScope Csv { get; } = new("partner", "csv", "admin");
    }

    internal static class TwoSources
    {
        internal static ScimProvisioningScope Hr { get; } = new("tenant", "owner", "admin");

        internal static ScimProvisioningScope Csv { get; } = new("partner", "csv", "admin");
    }

    internal static class Nested
    {
        internal static ScimProvisioningScope Scope { get; } = new("tenant", "owner", "admin");
    }

    internal static class ContactLabels
    {
        internal const string Schema = "urn:example:scim:schemas:extension:contacts:2.0:User";

        internal static readonly string[] PatchSchemas = [ScimMessageUris.PatchOp];

        internal static ScimResourceTypeDefinition Type { get; } = new(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [
                new ScimSchemaExtension(
                    new ScimSchemaDefinition(
                        Schema,
                        "Contacts",
                        [
                            new ScimAttributeDefinition(
                                "contacts",
                                ScimAttributeType.Complex,
                                multiValued: true,
                                subAttributes:
                                [
                                    new ScimAttributeDefinition("value", ScimAttributeType.Text),
                                    new ScimAttributeDefinition("label", ScimAttributeType.Text),
                                    new ScimAttributeDefinition(
                                        "token",
                                        ScimAttributeType.Text,
                                        mutability: ScimMutability.WriteOnly,
                                        returned: ScimReturned.Never),
                                ]),
                        ]),
                    false),
            ]);
    }
}
