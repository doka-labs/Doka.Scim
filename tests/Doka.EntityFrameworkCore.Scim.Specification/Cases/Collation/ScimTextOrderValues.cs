namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimTextOrderSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimTextOrderValues
{
    internal const string Wide = "\uFFEE";
    internal const string Supplementary = "\U00010000";

    internal static readonly ScimResourceTypeDefinition Label = CreateLabel(ScimUniqueness.None);
    internal static readonly ScimResourceTypeDefinition UniqueLabel = CreateLabel(ScimUniqueness.Server);

    internal static readonly ScimResourceTypeDefinition Group = CreateGroup();

    internal static readonly ScimResourceCatalog Catalog = new(
    [
        ScimMembershipValues.MemberTypeLab.Upper, ScimMembershipValues.MemberTypeLab.Lower, Group, Label,
    ]);

    internal static readonly ScimProvisioningScope Scope = new(
        "text-order",
        "source",
        "test",
        serviceBase: new Uri("https://scim.example/scim/v2/"),
        referenceTypes: [ScimMembershipValues.MemberTypeLab.Upper, ScimMembershipValues.MemberTypeLab.Lower, Group]);

    internal static readonly string[] Tags = ["B", "a"];

    /// <summary>Gets the labels in creation order; every code also serves as ID, link and note where it can.</summary>
    internal static readonly string[] Codes = ["b", "12", "A", Supplementary, "a", "1", "B", Wide];

    internal static readonly Dictionary<ScimTextOrder, string[]> Ordered = new()
    {
        [ScimTextOrder.CodePoint] = ["1", "12", "A", "B", "a", "b", Wide, Supplementary],
        [ScimTextOrder.UnicodeCollation] = [Wide, "1", "12", "a", "A", "b", "B", Supplementary],
    };

    internal static readonly Dictionary<ScimTextOrder, string[]> OrderedAscii = Ordered.ToDictionary(
        pair => pair.Key,
        pair => pair
            .Value
            .Where(code => code is not (Wide or Supplementary))
            .ToArray());

    private static ScimResourceTypeDefinition CreateLabel(
        ScimUniqueness linkUniqueness
    ) => new(
        "Label",
        "/Labels",
        new ScimSchemaDefinition(
            "urn:example:label",
            "Label",
            [
                new ScimAttributeDefinition("code", ScimAttributeType.Text, caseExact: true),
                new ScimAttributeDefinition("note", ScimAttributeType.Text, caseExact: false),
                new ScimAttributeDefinition(
                    "link",
                    ScimAttributeType.Reference,
                    referenceTypes: [ScimReferenceTypes.External],
                    uniqueness: linkUniqueness),
                new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true, caseExact: true),
            ]));

    /// <summary>A group type whose members name one of two user types that differ only in case.</summary>
    private static ScimResourceTypeDefinition CreateGroup()
    {
        var definition = ScimIdentitySchemas.Group;
        var fields = definition.Attributes.Select(field => field.Name != "members"
            ? field
            : new ScimAttributeDefinition(
                field.Name,
                field.Type,
                multiValued: true,
                subAttributes: field.SubAttributes.Select(child => child.Name switch
                {
                    "$ref" => new ScimAttributeDefinition(
                        child.Name,
                        child.Type,
                        caseExact: child.CaseExact,
                        mutability: child.Mutability,
                        referenceTypes: ["Badge", "badge"]),
                    "type" => new ScimAttributeDefinition(
                        child.Name,
                        child.Type,
                        caseExact: true,
                        mutability: child.Mutability),
                    _ => child,
                })));

        return new ScimResourceTypeDefinition(
            "Group",
            "/Groups",
            new ScimSchemaDefinition(definition.Id, definition.Name, fields));
    }
}
