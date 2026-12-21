namespace Doka.Scim.Protocol.Resources;

/// <summary>A bounded exception for a named optional read-write attribute of one resource type.</summary>
[PublicAPI]
public sealed record ScimPutRule(
    string SchemaId,
    string Attribute,
    JsonElement? DefaultValue = null
);
