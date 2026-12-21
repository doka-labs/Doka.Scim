namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimResourceTypeMatching
{
    extension(
        ScimResourceTypeDefinition expected
    )
    {
        internal bool MatchesCollection(
            string name,
            string endpoint,
            string schemaId
        ) => expected.Name == name && expected.Endpoint == endpoint && expected.BaseSchema.Id == schemaId;
    }
}
