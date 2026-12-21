namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimUniquePolicySpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimUniquePolicyValues
{
    internal const string Schema = "urn:example:Asset";

    /// <summary>Gets the inventory most cases write to.</summary>
    internal static ScimProvisioningScope Main { get; } = new("tenant", "source", "admin");

    /// <summary>Gets a second inventory of the same tenant.</summary>
    internal static ScimProvisioningScope Other { get; } = new("tenant", "second", "admin");

    internal static class MismatchedReferences
    {
        internal static ScimResourceTypeDefinition Original { get; } = LinkedAsset(ScimUniqueness.None);

        internal static ScimResourceTypeDefinition LinkedAsset(
            ScimUniqueness mode
        ) => new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                Schema,
                "Asset",
                [
                    new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    new ScimAttributeDefinition(
                        "links",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        subAttributes:
                        [
                            new ScimAttributeDefinition(
                                "$ref",
                                ScimAttributeType.Reference,
                                referenceTypes: ["Asset"],
                                uniqueness: mode),
                        ]),
                ]));
    }

    internal static class DeclaredRoute
    {
        internal static ScimResourceTypeDefinition Original { get; } = WorkerAsset(ScimUniqueness.None);

        internal static ScimResourceTypeDefinition WorkerAsset(
            ScimUniqueness mode
        ) => new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                Schema,
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "worker",
                        ScimAttributeType.Reference,
                        referenceTypes: ["Worker"],
                        uniqueness: mode),
                    new ScimAttributeDefinition("user", ScimAttributeType.Reference, referenceTypes: ["User"]),
                ]));
    }
}
