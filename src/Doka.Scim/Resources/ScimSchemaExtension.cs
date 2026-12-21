namespace Doka.Scim;

/// <summary>Associates an extension schema with a resource type.</summary>
/// <param name="Schema">The schema owning the extension attributes.</param>
/// <param name="Required">Whether resources of this type must include the extension.</param>
[PublicAPI]
public sealed record ScimSchemaExtension(
    ScimSchemaDefinition Schema,
    bool Required
);
