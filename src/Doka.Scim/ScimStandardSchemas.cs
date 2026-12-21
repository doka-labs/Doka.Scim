namespace Doka.Scim;

/// <summary>Provides the standard schema descriptors for service, identity and device resources.</summary>
[PublicAPI]
public static class ScimStandardSchemas
{
    /// <summary>Gets the shared immutable registry used as a basis for a host's authorized schema catalog.</summary>
    public static ScimSchemaRegistry Registry { get; } = new(
    [
        ScimIdentitySchemas.User, ScimIdentitySchemas.Group, ScimIdentitySchemas.EnterpriseUser,
        ScimDiscoverySchemas.ServiceProviderConfig, ScimDiscoverySchemas.ResourceType, ScimDiscoverySchemas.Schema,
        .. ScimDeviceSchemas.All,
    ]);
}
