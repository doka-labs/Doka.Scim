namespace Doka.Scim.Protocol.Discovery;

/// <summary>Describes the schema catalog a host has authorized for one tenant, source, and caller.</summary>
[PublicAPI]
public sealed class ScimDiscoveryAccess
{
    private readonly bool _hasHostRegistry;

    /// <summary>
    ///     Creates a per-request view using a trusted external SCIM base address and canonical schema and field
    ///     policies.
    /// </summary>
    /// <remarks>
    ///     Without <paramref name="resourceTypes" />, discovery and Bulk below a group mapped by
    /// <c>MapScimProvider</c> use the resource types that group was mapped with. Supplied resource types and a
    ///     supplied <paramref name="registry" /> narrow that view.
    /// </remarks>
    public ScimDiscoveryAccess(
        string tenantId,
        string sourceId,
        Uri serviceBase,
        Func<ScimSchemaDefinition, bool> canReadSchema,
        Func<ScimSchemaDefinition, string, bool> canReadAttribute,
        ScimSchemaRegistry? registry = null,
        IEnumerable<ScimResourceTypeDefinition>? resourceTypes = null,
        ScimServiceCapabilities? capabilities = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(serviceBase);
        ScimServiceBase.Validate(serviceBase);
        ArgumentNullException.ThrowIfNull(canReadSchema);
        ArgumentNullException.ThrowIfNull(canReadAttribute);

        TenantId = tenantId;
        SourceId = sourceId;
        ServiceBase = serviceBase;
        CanReadSchema = canReadSchema;
        CanReadAttribute = canReadAttribute;
        var catalog = resourceTypes is null
            ? null
            : new ScimResourceCatalog(resourceTypes);

        _hasHostRegistry = registry is not null;
        HasResourceCatalog = catalog is not null;
        ResourceTypes = catalog?.ResourceTypes ?? [];
        Registry = registry is null
            ? catalog?.Schemas ?? ScimStandardSchemas.Registry
            : new ScimSchemaRegistry(registry.Schemas.Select(schema => AsMountedBase(ResourceTypes, schema)));

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < ResourceTypes.Length; i++)
        {
            var type = ResourceTypes[i];
            if (!ContainsDescriptor(Registry, type.BaseSchema)
                || type.Extensions.Any(extension => !ContainsDescriptor(Registry, extension.Schema)))
            {
                throw new ArgumentException(
                    "Resource types must use the active registry descriptors.",
                    nameof(resourceTypes));
            }
        }

        Capabilities = capabilities;
    }

    private ScimDiscoveryAccess(
        ScimDiscoveryAccess host,
        ScimResourceCatalog mounted
    )
    {
        TenantId = host.TenantId;
        SourceId = host.SourceId;
        ServiceBase = host.ServiceBase;
        CanReadSchema = host.CanReadSchema;
        CanReadAttribute = host.CanReadAttribute;
        Capabilities = host.Capabilities;
        Channel = host.Channel;
        ChannelOperations = host.ChannelOperations;
        ChannelPolicy = host.ChannelPolicy;
        HasResourceCatalog = true;
        ResourceTypes = ChannelPolicy is { } policy
            ? [.. mounted.ResourceTypes.Where(type => policy.For(type) is not null)]
            : mounted.ResourceTypes;

        Registry = mounted.Schemas;
    }

    /// <summary>Gets the authorized tenant identity.</summary>
    public string TenantId { get; }

    /// <summary>Gets the authorized provisioning source identity in the tenant.</summary>
    public string SourceId { get; }

    internal bool HasResourceCatalog { get; }

    internal ImmutableArray<ScimResourceTypeDefinition> ResourceTypes { get; }

    internal ScimServiceCapabilities? Capabilities { get; }

    /// <summary>Gets the configured channel the caller runs as, or null for a caller without a channel.</summary>
    internal ScimChannel? Channel { get; private init; }

    /// <summary>Gets the operations of the configured channel the caller runs as, or null without channels.</summary>
    internal ScimChannelOperations? ChannelOperations { get; private init; }

    /// <summary>Gets the field tables of the caller's channel that narrow the mounted types, or null.</summary>
    private ScimChannelPolicy? ChannelPolicy { get; init; }

    internal Uri ServiceBase { get; }

    internal Func<ScimSchemaDefinition, bool> CanReadSchema { get; }

    internal Func<ScimSchemaDefinition, string, bool> CanReadAttribute { get; }

    internal ScimSchemaRegistry Registry { get; }

    private static bool ContainsDescriptor(
        ScimSchemaRegistry registry,
        ScimSchemaDefinition schema
    ) => registry.TryResolveSchemaPrefix(schema.Id, out var registered) && ReferenceEquals(schema, registered);

    internal ScimDiscoveryAccess ForEndpoint(
        ScimResourceCatalog? catalog
    )
    {
        if (catalog is null)
        {
            return this;
        }

        // WHY: A host that passes neither resource types nor a registry has not narrowed anything. Its view is the
        // catalog the routes were mapped with, so discovery and Bulk describe exactly what the resource routes serve.
        if (!HasResourceCatalog
            && !_hasHostRegistry)
        {
            return new ScimDiscoveryAccess(this, catalog);
        }

        bool IsMounted(
            ScimSchemaDefinition schema
        ) => ContainsDescriptor(catalog.Schemas, schema);

        if (HasResourceCatalog
            && Registry.Schemas.All(IsMounted)
            && ResourceTypes.All(catalog.ResourceTypes.Contains))
        {
            return this;
        }

        var allowed = new ScimSchemaRegistry(Registry.Schemas.Where(IsMounted));

        // WHY: A host registry without host resource types narrows the mounted types to those it fully describes.
        bool IsDescribed(
            ScimResourceTypeDefinition type
        ) => ContainsDescriptor(allowed, type.BaseSchema)
            && type.Extensions.All(extension => ContainsDescriptor(allowed, extension.Schema));

        return new ScimDiscoveryAccess(
            TenantId,
            SourceId,
            ServiceBase,
            CanReadSchema,
            CanReadAttribute,
            allowed,
            HasResourceCatalog
                ? ResourceTypes.Where(catalog.ResourceTypes.Contains)
                : catalog.ResourceTypes.Where(type => IsDescribed(type)
                    && (ChannelPolicy is null || ChannelPolicy.For(type) is not null)),
            Capabilities)
        {
            Channel = Channel,
            ChannelOperations = ChannelOperations,
            ChannelPolicy = ChannelPolicy,
        };
    }

    /// <summary>
    ///     Narrows the view to the configured channel: its granted resource types, the schemas and attributes it may
    ///     read, and its operations for the service configuration.
    /// </summary>
    internal ScimDiscoveryAccess ForChannel(
        ScimChannelEntry entry
    )
    {
        var policy = entry.Policy;

        // WHY: Without host resource types the view stays open to the catalog the routes are mapped with, and the
        // channel narrows that catalog once the endpoint binds it.
        var granted = HasResourceCatalog
            ? ResourceTypes
                .Where(type => policy.For(type) is not null)
                .ToArray()
            : null;

        return new ScimDiscoveryAccess(
            TenantId,
            SourceId,
            ServiceBase,
            schema => CanReadSchema(schema) && policy.CanReadSchema(schema.Id),
            (schema, path) => CanReadAttribute(schema, path) && policy.CanReadAttribute(schema.Id, path),
            _hasHostRegistry
                ? Registry
                : null,
            granted,
            Capabilities)
        {
            Channel = entry.Channel,
            ChannelOperations = entry.Channel.Operations,
            ChannelPolicy = policy,
        };
    }

    /// <summary>Gets the resource base form of a schema that a mounted resource type uses as its base schema.</summary>
    private static ScimSchemaDefinition AsMountedBase(
        ImmutableArray<ScimResourceTypeDefinition> resourceTypes,
        ScimSchemaDefinition schema
    ) => resourceTypes.Any(type
        => type.BaseSchema.Id == schema.Id && ReferenceEquals(type.BaseSchema, schema.AsResourceBase()))
        ? schema.AsResourceBase()
        : schema;
}
