namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimResourceServiceSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimResourceServiceValues
{
    internal const string StaffSchema = "urn:example:staff";

    internal static readonly ScimSchemaDefinition UniqueLabels = new(
        "urn:example:labels",
        "Labels",
        [
            new ScimAttributeDefinition("codes", ScimAttributeType.Text, true, uniqueness: ScimUniqueness.Server),
            new ScimAttributeDefinition("serial", ScimAttributeType.WholeNumber, uniqueness: ScimUniqueness.Global),
        ]);

    internal static readonly ScimResourceTypeDefinition UniqueBadge = new(
        "Badge",
        "/Badges",
        Shared.Type.BaseSchema,
        [new ScimSchemaExtension(UniqueLabels, false)]);

    internal static readonly ScimResourceTypeDefinition TaggedAsset = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:Asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "tags",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("code", ScimAttributeType.Text, uniqueness: ScimUniqueness.Server),
                        new ScimAttributeDefinition("display", ScimAttributeType.Text),
                    ]),
                new ScimAttributeDefinition("code", ScimAttributeType.Text, uniqueness: ScimUniqueness.Server),
            ]));

    internal static readonly ScimProvisioningScope SecondSource = new("tenant", "second", "actor");

    internal static readonly ScimProvisioningScope ServiceBase =
        Shared.Scope.WithServiceBase(new Uri("https://example.test/scim/v2/"));

    internal static readonly ScimResourceTypeDefinition TypedLedger = new(
        "Ledger",
        "/Ledgers",
        new ScimSchemaDefinition(
            "urn:example:Ledger",
            "Ledger",
            [
                new ScimAttributeDefinition(
                    "entries",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition("costCode", ScimAttributeType.WholeNumber),
                    ]),
            ]));

    internal static readonly ScimResourceTypeDefinition LabeledLedger = new(
        "Ledger",
        "/Ledgers",
        new ScimSchemaDefinition(
            "urn:example:Ledger",
            "Ledger",
            [
                new ScimAttributeDefinition(
                    "entries",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("costCode", ScimAttributeType.WholeNumber),
                    ]),
            ]));

    internal static readonly ScimProvisioningScope EntryValueWriter =
        Shared.Scope.WithWritePolicy((_, field) => field is "entries" or "entries.value" or "entries.type");

    internal static readonly ScimProvisioningScope EntryLabelWriter =
        Shared.Scope.WithWritePolicy((_, field) => field is "entries" or "entries.label");

    internal static readonly ScimResourceTypeDefinition Employee = new(
        "Employee",
        "/Staff",
        ScimIdentityResourceTypes.User.BaseSchema);

    internal static readonly ScimResourceTypeDefinition Site = new(
        "Site",
        "/Sites",
        ScimIdentityResourceTypes.Group.BaseSchema);

    internal static readonly Dictionary<string, ScimResourceTypeDefinition> UserTypes = new(StringComparer.Ordinal)
    {
        ["User"] = ScimIdentityResourceTypes.User,
        ["Employee"] = Employee,
    };

    internal static readonly Dictionary<string, ScimResourceTypeDefinition> GroupTypes = new(StringComparer.Ordinal)
    {
        ["Group"] = ScimIdentityResourceTypes.Group,
        ["Site"] = Site,
    };

    internal static readonly ScimProvisioningScope PendingEntra = Shared.Scope.WithEntraConnection("pending");

    internal static readonly ScimResourceTypeDefinition StaffBadge = new(
        "Badge",
        "/Badges",
        Shared.Type.BaseSchema,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    StaffSchema,
                    "Staff",
                    [new ScimAttributeDefinition("id", ScimAttributeType.Text)]),
                false),
        ]);

    internal static readonly ScimSchemaDefinition Labels = new(
        "urn:example:labels",
        "Labels",
        [new ScimAttributeDefinition("notes", ScimAttributeType.Text, multiValued: true)]);

    internal static readonly ScimResourceTypeDefinition LabeledBadge = new(
        "Badge",
        "/Badges",
        Shared.Type.BaseSchema,
        [new ScimSchemaExtension(Labels, false)]);

    internal static class Shared
    {
        internal static readonly ScimResourceTypeDefinition Type = new(
            "Badge",
            "/Badges",
            new ScimSchemaDefinition(
                "urn:example:Badge",
                "Badge",
                [
                    new ScimAttributeDefinition("label", ScimAttributeType.Text, required: true),
                    new ScimAttributeDefinition("notes", ScimAttributeType.Text, multiValued: true),
                ]));

        internal static readonly ScimProvisioningScope Scope = new("tenant", "source", "actor");
    }
}
