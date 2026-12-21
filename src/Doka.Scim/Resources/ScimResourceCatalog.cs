namespace Doka.Scim;

/// <summary>
///     Defines the resource collections and canonical schema descriptors served by one provider endpoint.
/// </summary>
[PublicAPI]
public sealed class ScimResourceCatalog
{
    /// <summary>Builds a catalog from the host's immutable type registrations.</summary>
    public ScimResourceCatalog(
        IEnumerable<ScimResourceTypeDefinition> resourceTypes
    )
    {
        ArgumentNullException.ThrowIfNull(resourceTypes);
        ResourceTypes = [.. resourceTypes];
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var endpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "/Me",
            "/Bulk",
            "/.search",
            "/ServiceProviderConfig",
            "/Schemas",
            "/ResourceTypes",
            "/Events",
            "/AsyncResults",
        };

        var schemas = new Dictionary<string, ScimSchemaDefinition>(StringComparer.OrdinalIgnoreCase);
        RegisterSchema(schemas, ScimDiscoverySchemas.Schema, nameof(resourceTypes));
        RegisterSchema(schemas, ScimDiscoverySchemas.ResourceType, nameof(resourceTypes));
        RegisterSchema(schemas, ScimDiscoverySchemas.ServiceProviderConfig, nameof(resourceTypes));
        foreach (var type in ResourceTypes)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (!ScimResourceIdentifier.IsAddressable(type.Id)
                || !ids.Add(type.Id))
            {
                throw new ArgumentException(
                    "Resource type discovery identifiers must be unique, non-reserved path segments.",
                    nameof(resourceTypes));
            }

            if (!names.Add(type.Name))
            {
                throw new ArgumentException(
                    "Resource type names must be unique within the endpoint.",
                    nameof(resourceTypes));
            }

            if (!TryReadLiteralRoute(type.Endpoint, out var route))
            {
                throw new ArgumentException(
                    "Expected literal path segments within the SCIM service.",
                    nameof(resourceTypes));
            }

            if (Overlaps(endpoints, route)
                || !endpoints.Add(route))
            {
                throw new ArgumentException("Resource collection routes cannot overlap.", nameof(resourceTypes));
            }

            RegisterTypeSchemas(schemas, type, nameof(resourceTypes));
        }

        Schemas = new ScimSchemaRegistry(schemas.Values);
    }

    /// <summary>Gets the default provisionable identity and device collections.</summary>
    public static ScimResourceCatalog Standard { get; } = new(
    [
        ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group,
        ScimDeviceResourceTypes.Device, ScimDeviceResourceTypes.EndpointApp,
    ]);

    /// <summary>Gets the resource types served at the registered routes.</summary>
    public ImmutableArray<ScimResourceTypeDefinition> ResourceTypes { get; }

    /// <summary>Gets the schemas reachable through these types and the discovery schema descriptors.</summary>
    public ScimSchemaRegistry Schemas { get; }

    private static bool TryReadLiteralRoute(
        string path,
        out string route
    )
    {
        var segments = path
            .Split('/')
            .Skip(1)
            .Select(Uri.UnescapeDataString)
            .ToArray();

        route = "/" + string.Join("/", segments);

        return path.StartsWith('/')
            && path
                .AsSpan()
                .IndexOfAny('{', '}')
            < 0
            && segments.All(part => part.Length != 0
                && part is not ("." or "..")
                && part
                    .AsSpan()
                    .IndexOfAny('/', '\\', '\0')
                < 0);
    }

    private static bool Overlaps(
        HashSet<string> endpoints,
        string route
    ) => endpoints.Any(existing => existing.StartsWith(route + "/", StringComparison.OrdinalIgnoreCase)
        || route.StartsWith(existing + "/", StringComparison.OrdinalIgnoreCase));

    private static void RegisterTypeSchemas(
        Dictionary<string, ScimSchemaDefinition> schemas,
        ScimResourceTypeDefinition type,
        string parameterName
    )
    {
        RegisterSchema(schemas, type.BaseSchema, parameterName);
        foreach (var extension in type.Extensions)
        {
            RegisterSchema(schemas, extension.Schema, parameterName);
            foreach (var method in ScimDeviceSchemas.BlePairingMethods)
            {
                if (ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, method.Id, out _))
                {
                    RegisterSchema(schemas, method, parameterName);
                }
            }
        }
    }

    private static void RegisterSchema(
        Dictionary<string, ScimSchemaDefinition> schemas,
        ScimSchemaDefinition schema,
        string parameterName
    )
    {
        if (schemas.TryAdd(schema.Id, schema)
            || ReferenceEquals(schemas[schema.Id], schema))
        {
            return;
        }

        throw new ArgumentException("A schema URI must identify one descriptor throughout the catalog.", parameterName);
    }
}
