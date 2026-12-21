namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCaseDistinctResourceTypesSpecification would exist once per server type; the
// cases share one instance of each value.
internal static class ScimCaseDistinctResourceTypesValues
{
    internal static class Badges
    {
        internal static ScimSchemaDefinition Schema { get; } = new(
            "urn:example:Badge",
            "Badge",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("serial", ScimAttributeType.Text, uniqueness: ScimUniqueness.Server),
            ]);
    }
}
