namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One authorized service mapping for a tenant and source. A new generation fences obsolete queued
/// effects.</summary>
[PublicAPI]
public sealed record ScimDeviceDeleteTarget(
    string Tenant,
    string Source,
    string Service,
    string Target,
    string Mapping,
    long Generation
)
{
    /// <summary>Gets the exact case-sensitive resource type authorized for this route.</summary>
    public string ResourceType { get; private init; } = ScimDeviceResourceTypes.Device.Name;

    /// <summary>Gets the registered service-relative endpoint authorized for this route.</summary>
    public string ResourceEndpoint { get; private init; } = ScimDeviceResourceTypes.Device.Endpoint;

    /// <summary>Gets the base Device schema required for this route.</summary>
    public string SchemaId { get; } = ScimDeviceSchemas.Device.Id;

    /// <summary>Binds a service withdrawal to a registered collection using the Device base schema.</summary>
    public static ScimDeviceDeleteTarget ForCollection(
        ScimResourceTypeDefinition type,
        string tenant,
        string source,
        string service,
        string target,
        string mapping,
        long generation
    )
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(type);
        if (type.BaseSchema.Id != ScimDeviceSchemas.Device.Id)
        {
            throw new ArgumentException("Expected a collection using the Device base schema.", nameof(type));
        }

        return new ScimDeviceDeleteTarget(tenant, source, service, target, mapping, generation)
        {
            ResourceType = type.Name,
            ResourceEndpoint = type.Endpoint,
        };
    }
}
