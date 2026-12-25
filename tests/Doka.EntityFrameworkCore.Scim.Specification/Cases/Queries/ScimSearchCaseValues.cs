namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimSearchCaseSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimSearchCaseValues
{
    internal static readonly ScimProvisioningScope DefaultWriter = new(
        "tenant",
        "last-default",
        "writer",
        putPolicy: new ScimPutPolicy(
            ScimIdentityResourceTypes.User,
            "v1",
            [
                new ScimPutRule(
                    ScimIdentityResourceTypes.User.BaseSchema.Id,
                    "displayName",
                    JsonSerializer.SerializeToElement("Original default")),
            ]));

    internal static readonly ScimProvisioningScope LaterReader = new(
        "tenant",
        "last-default",
        "reader",
        putPolicy: new ScimPutPolicy(
            ScimIdentityResourceTypes.User,
            "v2",
            [
                new ScimPutRule(
                    ScimIdentityResourceTypes.User.BaseSchema.Id,
                    "displayName",
                    JsonSerializer.SerializeToElement("Later default")),
            ]));

    internal static readonly string Enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

    internal static readonly ScimProvisioningScope ReadingScope = new("tenant", "decimal-extension", "client");

    internal static readonly ScimProvisioningScope PartnerWriter = new("tenant", "partners", "writer");

    internal static readonly ScimSchemaDefinition Measure = new(
        "urn:example:measure",
        "Measure",
        [new ScimAttributeDefinition("reading", ScimAttributeType.FractionalNumber)]);

    internal static readonly ScimResourceTypeDefinition MeasuredUser = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [new ScimSchemaExtension(Measure, false)]);

    internal static readonly string[] Readings =
    [
        "-1.0e100000000000000000000",
        "1.0e100000000000000000000",
        "10.00e99999999999999999999",
        "1.00000000000000000000000000000000000000001e100000000000000000000",
    ];

    internal static readonly Dictionary<string, ScimResourceTypeDefinition> Types = new(StringComparer.Ordinal)
    {
        ["User"] = ScimIdentityResourceTypes.User,
        ["Group"] = ScimIdentityResourceTypes.Group,
    };

    internal static readonly string Variant = new('b', 64);

    internal static class MembershipLab
    {
        internal static readonly ScimProvisioningScope Scope = new(
            "tenant",
            "teams",
            "client",
            serviceBase: new Uri("https://scim.example/scim/v2/"));

        internal static readonly ScimResourceTypeDefinition SiteType = new(
            "Site",
            "/inventory/Sites",
            ScimIdentityResourceTypes.Group.BaseSchema);

        internal static readonly ScimResourceTypeDefinition StaffType = new(
            "User",
            "/Staff:People",
            ScimIdentityResourceTypes.User.BaseSchema);

        internal static readonly ScimProvisioningScope AliasScope = new(
            "tenant",
            "named-members",
            "client",
            serviceBase: Scope.ServiceBase,
            referenceTypes: [StaffType, ScimIdentityResourceTypes.Group, SiteType]);
    }

    internal static class TypedLab
    {
        internal static readonly ScimResourceTypeDefinition Target = new(
            "Contract",
            "/%41greements%3aSigned",
            new ScimSchemaDefinition("urn:example:2.0:Contract", "Contract", []));

        internal static readonly ScimProvisioningScope Scope = new(
            "tenant",
            "forms",
            "client",
            serviceBase: new Uri("https://scim.example/v2/"),
            referenceTypes: [Target]);

        internal static readonly ScimSchemaDefinition Schema = new(
            "urn:example:2.0:Entry",
            "Entry",
            [
                new ScimAttributeDefinition("weight", ScimAttributeType.FractionalNumber),
                new ScimAttributeDefinition("stamp", ScimAttributeType.DateTime),
                new ScimAttributeDefinition("payload", ScimAttributeType.Binary),
                new ScimAttributeDefinition("parts", ScimAttributeType.Binary, multiValued: true),
                new ScimAttributeDefinition("target", ScimAttributeType.Reference, referenceTypes: ["uri"]),
                new ScimAttributeDefinition("guide", ScimAttributeType.Reference, referenceTypes: ["external"]),
                new ScimAttributeDefinition("identifier", ScimAttributeType.Reference, referenceTypes: ["uri"]),
                new ScimAttributeDefinition("flag", ScimAttributeType.Boolean),
                new ScimAttributeDefinition(
                    "links",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition(
                            "$ref",
                            ScimAttributeType.Reference,
                            referenceTypes: ["Contract"],
                            uniqueness: ScimUniqueness.Server),
                    ]),
                new ScimAttributeDefinition(
                    "lines",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("amount", ScimAttributeType.WholeNumber),
                        new ScimAttributeDefinition("note", ScimAttributeType.Text),
                        new ScimAttributeDefinition("Primary", ScimAttributeType.Boolean),
                    ]),
            ]);

        internal static readonly ScimResourceTypeDefinition Type = new("Entry", "/Entries", Schema);

        internal static readonly ScimProvisioningScope Limited =
            Scope.WithReadPolicy((_, path) => path != "lines.amount");

        internal static readonly string[] Entries =
        [
            """
            {"schemas":["urn:example:2.0:Entry"],"weight":1.20e-100,"stamp":"2000-01-01T10:00:00Z",
            "target":"../Devices/AbC","identifier":"urn:example:devices:AbC",
            "guide":"guides/start?lang=en#topic","payload":"ABEi","flag":false,"parts":["AQ==","Ag=="],
            "links":[{"$ref":"https://scim.example/v9/Agreements%3aSigned/A"}],
            "lines":[{"label":"Stra\u00dfe","amount":7},{"label":"Other","amount":42}]}
            """,
            """
            {"schemas":["urn:example:2.0:Entry"],"weight":1.20001e-100,"stamp":"2000-01-01T10:00:00",
            "target":"https://other.example/Devices/AbC","payload":"ARIi","parts":["AAEC",""],
            "lines":[{"label":"STRASSE","amount":42}]}
            """,
        ];

        internal static readonly string[] LineEntries =
        [
            """[{"amount":3}]""",
            """[{"label":"visible"},{"amount":5}]""",
            """[{"note":"assigned"}]""",
            """[{"amount":1},{"label":"brav\u0000o"}]""",
            """[{"label":"zulu"},{"label":"alpha","primary":true}]""",
            """[{"label":"charlie"}]""",
        ];
    }

    internal static class SearchLab
    {
        internal static readonly ScimProvisioningScope Scope = new("tenant", "Source", "client");

        internal static readonly string SharedPrefix = new('x', 350);
    }

    internal static class MemberPageLab
    {
        internal static readonly ScimProvisioningScope Scope = new(
            "tenant",
            "native-membership-sort",
            "caller",
            serviceBase: new Uri("https://test.example/scim/v2/"));

        internal static readonly Dictionary<bool, Func<IEnumerable<KeyValuePair<string, string?>>,
            IOrderedEnumerable<KeyValuePair<string, string?>>>> Orders = new()
        {
            [false] = displays => displays
                .OrderBy(entry => entry.Value is null)
                .ThenBy(entry => entry.Value, StringComparer.Ordinal),
            [true] = displays => displays
                .OrderByDescending(entry => entry.Value is null)
                .ThenByDescending(entry => entry.Value, StringComparer.Ordinal),
        };
    }

    internal static class BadgeLab
    {
        internal const string Urn = "urn:example:2.0:Badge";
        internal const string ExtensionUrn = "urn:example:2.0:BadgeExtension";

        internal static readonly ScimProvisioningScope Scope = new("tenant", "badges", "client");

        internal static readonly ScimResourceTypeDefinition Type = new(
            "Badge",
            "/Badges",
            new ScimSchemaDefinition(Urn, "Badge", [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
            [
                new ScimSchemaExtension(
                    new ScimSchemaDefinition(
                        ExtensionUrn,
                        "Badge extension",
                        [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                    false),
            ]);
    }

    internal static class EndpointLab
    {
        internal static readonly ScimProvisioningScope Scope = MembershipLab.AliasScope;
    }
}
