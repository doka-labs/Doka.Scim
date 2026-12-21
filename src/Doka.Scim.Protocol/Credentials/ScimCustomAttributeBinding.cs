namespace Doka.Scim.Protocol.Credentials;

/// <summary>Identifies the private write-only attributes belonging to a single registered source resource.</summary>
[PublicAPI]
public sealed record ScimCustomAttributeBinding(
    string Tenant,
    string Source,
    string ResourceId,
    string BaseSchema
);
