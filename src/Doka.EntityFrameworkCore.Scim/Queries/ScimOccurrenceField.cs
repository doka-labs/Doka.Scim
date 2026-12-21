namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimOccurrenceField(
    string Schema,
    string Path,
    ScimAttributeDefinition Attribute
);
