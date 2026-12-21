namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCustomAttributeSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimCustomAttributeValues
{
    internal static readonly ScimProvisioningScope AssetScope = new("tenant", "directory", "client");

    internal static readonly ScimResourceTypeDefinition ImmutableAsset = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:Asset",
            "Asset",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition(
                    "serials",
                    ScimAttributeType.Text,
                    multiValued: true,
                    mutability: ScimMutability.Immutable),
            ]));

    /// <summary>What a race left behind and what the follow-up attempts observed.</summary>
    internal static readonly string[] SettlementOutcomes =
    [
        "activation;records=1;duplicate=uniqueness;claims=1", "writer;policies=0;conflict=409;activated=1",
    ];

    internal static class ListLab
    {
        internal static readonly ScimResourceTypeDefinition Type = new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "routes",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        returned: ScimReturned.Never,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("type", ScimAttributeType.Text),
                            new ScimAttributeDefinition("value", ScimAttributeType.Text),
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition("memo", ScimAttributeType.Text, returned: ScimReturned.Never),
                        ]),
                    new ScimAttributeDefinition(
                        "offices",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("value", ScimAttributeType.Text),
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "internalKey",
                                ScimAttributeType.Text,
                                mutability: ScimMutability.WriteOnly,
                                returned: ScimReturned.Never),
                        ]),
                ]));
    }

    internal static class BadgeSubject
    {
        internal static readonly ScimSchemaDefinition Schema = new(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition(
                    "token",
                    ScimAttributeType.Text,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never),
            ]);

        internal static readonly ScimResourceTypeDefinition Type = new(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [new ScimSchemaExtension(Schema, false)]);

        internal static readonly ScimProvisioningScope Scope = new("tenant", "idp", "writer");

        internal static readonly ScimProvisioningScope
            Limited = Scope.WithWritePolicy((_, field) => field != "schemas");

        internal static readonly object AddToken = new
        {
            op = "add",
            path = Schema.Id + ":token",
            value = "fixture",
        };

        internal static readonly object Withdraw = new
        {
            op = "replace",
            path = "schemas",
            value = new[] { Type.BaseSchema.Id },
        };

        internal static readonly object ClearToken = new
        {
            op = "remove",
            path = Schema.Id + ":token",
        };
    }

    internal static class GlobalReferences
    {
        internal static readonly ScimResourceTypeDefinition Old = Asset(ScimUniqueness.None);

        internal static readonly ScimResourceTypeDefinition Upgraded = Asset(ScimUniqueness.Global);

        internal static readonly ScimProvisioningScope One = new(
            "tenant",
            "one",
            "admin",
            serviceBase: new Uri("https://one.example/scim/v2/"),
            referenceTypes: [ScimIdentityResourceTypes.User]);

        internal static readonly ScimProvisioningScope Two = new(
            "tenant",
            "two",
            "admin",
            serviceBase: new Uri("https://two.example/scim/v2/"),
            referenceTypes: [ScimIdentityResourceTypes.Group]);

        internal static ScimResourceTypeDefinition Asset(
            ScimUniqueness mode,
            bool sealedValues
        ) => new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:Asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "label",
                        ScimAttributeType.Text,
                        uniqueness: mode,
                        returned: sealedValues
                            ? ScimReturned.Never
                            : ScimReturned.Default),
                ]));

        private static ScimResourceTypeDefinition Asset(
            ScimUniqueness mode
        ) => new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:Asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "link",
                        ScimAttributeType.Reference,
                        uniqueness: mode,
                        returned: ScimReturned.Never,
                        referenceTypes: ["external"]),
                ]));
    }

    internal static class ActivationRace
    {
        internal static readonly ScimProvisioningScope Scope = new("tenant", "source", "admin");
    }

    internal static class ObjectLab
    {
        internal static readonly ScimResourceTypeDefinition Type = new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "material",
                        ScimAttributeType.Complex,
                        mutability: ScimMutability.WriteOnly,
                        returned: ScimReturned.Never,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition("issuer", ScimAttributeType.Text, required: true),
                        ]),
                ]));
    }
}
