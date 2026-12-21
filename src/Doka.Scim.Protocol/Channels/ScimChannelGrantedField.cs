namespace Doka.Scim.Protocol.Channels;

/// <summary>A configured field path resolved to its canonical schema URI, path and attribute definition.</summary>
internal readonly record struct ScimChannelGrantedField(
    string Schema,
    string Path,
    ScimAttributeDefinition Attribute,
    string? Parent,
    ScimMutability Mutability,
    string? TypeValue
)
{
    internal bool ReadOnly => Mutability == ScimMutability.ReadOnly;
}
