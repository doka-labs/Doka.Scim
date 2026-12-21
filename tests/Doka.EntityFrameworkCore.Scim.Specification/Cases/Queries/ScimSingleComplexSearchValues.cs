namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimSingleComplexSearchSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimSingleComplexSearchValues
{
    internal const string StaffSchema = "urn:example:staff";

    internal static class StaffSearch
    {
        internal static readonly ScimSchemaDefinition Schema = new(
            StaffSchema,
            "Staff",
            [
                new ScimAttributeDefinition(
                    "job",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("title", ScimAttributeType.Text),
                        new ScimAttributeDefinition("office", ScimAttributeType.Text),
                    ]),
            ]);
    }
}
