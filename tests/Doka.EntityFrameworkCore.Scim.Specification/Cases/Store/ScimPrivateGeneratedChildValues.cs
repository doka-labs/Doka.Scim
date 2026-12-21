namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimPrivateGeneratedChildSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimPrivateGeneratedChildValues
{
    internal static readonly string[] InitialCards = ["east", "west"];

    internal static readonly string[] UpdatedCards = ["west", "north", "east"];

    internal static readonly ScimResourceTypeDefinition CardList = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            Shared.Schema,
            "Asset",
            [
                new ScimAttributeDefinition(
                    "cards",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    returned: ScimReturned.Never,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "stamp",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                    ]),
            ]));

    internal static class Shared
    {
        internal const string Schema = "urn:example:private-owner";

        internal static readonly ScimResourceTypeDefinition Type = new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                Schema,
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "card",
                        ScimAttributeType.Complex,
                        returned: ScimReturned.Never,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "stamp",
                                ScimAttributeType.Text,
                                required: true,
                                mutability: ScimMutability.ReadOnly),
                        ]),
                ]));

        internal static readonly ScimProvisioningScope Scope =
            new ScimProvisioningScope("tenant", "feed", "actor").WithWritePolicy((_, path) => path != "card.stamp");
    }
}
