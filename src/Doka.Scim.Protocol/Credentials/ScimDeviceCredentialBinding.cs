namespace Doka.Scim.Protocol.Credentials;

/// <summary>Identifies one source-owned authoritative field for authenticated credential protection.</summary>
[PublicAPI]
public sealed record ScimDeviceCredentialBinding(
    string TenantId,
    string SourceId,
    string ResourceId,
    string SchemaId,
    string Attribute
);
