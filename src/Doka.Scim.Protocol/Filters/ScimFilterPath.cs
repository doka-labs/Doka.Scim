namespace Doka.Scim.Protocol.Filters;

/// <summary>A named attribute in an optional schema namespace with an optional child.</summary>
[PublicAPI]
public sealed record ScimFilterPath(
    string? Schema,
    string Attribute,
    string? SubAttribute
)
{
    internal ScimSchemaDefinition? ResolveSchema(
        ScimResourceTypeDefinition type
    ) => Schema is null || string.Equals(Schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
        ? type.BaseSchema
        : type.FindExtension(Schema);
}
