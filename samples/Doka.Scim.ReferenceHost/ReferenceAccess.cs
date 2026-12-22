using Doka.Scim.Discovery;

namespace Doka.Scim.ReferenceHost;

internal sealed partial class ReferenceAccess : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
{
    private static readonly ScimSchemaDefinition s_assignment = new(
        "urn:example:scim:schemas:extension:assignment:2.0:User",
        "Assignment",
        [
            new ScimAttributeDefinition("level", ScimAttributeType.WholeNumber),
            new ScimAttributeDefinition("office", ScimAttributeType.Text),
        ]);

    private readonly Uri _base;
    private readonly Dictionary<string, Client> _clients;
    private readonly ReferenceSecurityEvents? _events;
    private readonly string _issuer;
    private readonly ReferenceLimits _limits;

    internal ReferenceAccess(
        IConfiguration config
    )
    {
        _base = ReferenceHostApplication.RequireHttpsAddress(config, "Scim:ServiceBase");
        if (_base.AbsolutePath is not ("/scim/v2" or "/scim/v2/"))
        {
            throw new InvalidOperationException("Scim:ServiceBase must point to the mounted /scim/v2 endpoint.");
        }

        _issuer = ReferenceHostApplication
            .RequireHttpsAddress(config, "Authentication:Authority")
            .AbsoluteUri
            .TrimEnd('/');

        Catalog = ReferenceConformanceTypes.Catalog(config, Types);
        _limits = ReferenceLimits.Read(config);

        _clients = new Dictionary<string, Client>(StringComparer.Ordinal);
        foreach (var section in config
            .GetSection("Scim:Clients")
            .GetChildren())
        {
            var client = new Client(section, Catalog);
            if (!_clients.TryAdd(client.Subject, client))
            {
                throw new InvalidOperationException("Each Subject in Scim:Clients must identify exactly one binding.");
            }
        }

        _events = ReferenceSecurityEvents.Read(config);
        if (_events?.Feeds.Any(feed => !_clients.ContainsKey(feed.Client)) == true)
        {
            throw new InvalidOperationException(
                "Each feed in Scim:SecurityEvents:Feeds must name a configured client.");
        }
    }

    /// <summary>Gets the resource types the host mounts: the reference types and the optional test type.</summary>
    internal IReadOnlyList<ScimResourceTypeDefinition> Catalog { get; }

    internal static IReadOnlyList<ScimResourceTypeDefinition> Types { get; } =
    [
        new(
            ScimIdentityResourceTypes.User.Name,
            ScimIdentityResourceTypes.User.Endpoint,
            ScimIdentitySchemas.User,
            [.. ScimIdentityResourceTypes.User.Extensions, new ScimSchemaExtension(s_assignment, false)])
        {
            Description = ScimIdentityResourceTypes.User.Description,
        },
        ScimIdentityResourceTypes.Group,
    ];

    // WHY: IScimDiscoveryAccessResolver declares ValueTask for this member.
    public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimDiscoveryEndpoint endpoint,
        CancellationToken cancellationToken
    )
    {
        var subject = ReadSubject(caller);
        _clients.TryGetValue(subject ?? string.Empty, out var client);
        if (client is null
            && endpoint != ScimDiscoveryEndpoint.ServiceProviderConfig)
        {
            return ValueTask.FromResult<ScimDiscoveryAccess?>(null);
        }

        var capabilities = CreateCapabilities(client, caller);
        var configuration = ScimDiscoverySchemas.ServiceProviderConfig.Id;
        var publicConfiguration = endpoint == ScimDiscoveryEndpoint.ServiceProviderConfig
            && client?.CanReadSchema(configuration) != true;

        var metadata = ScimDiscoverySchemas.Schema.Id;
        var defaultSchemaMetadata = endpoint == ScimDiscoveryEndpoint.Schemas
            && client is not null
            && !client.CanReadSchema(metadata);

        var typeMetadata = ScimDiscoverySchemas.ResourceType.Id;
        var defaultTypeMetadata = endpoint == ScimDiscoveryEndpoint.ResourceTypes
            && client is not null
            && !client.CanReadSchema(typeMetadata);

        bool CanRead(
            ScimSchemaDefinition schema,
            string path
        )
        {
            if (publicConfiguration && schema.Id == configuration)
            {
                return IsPublicCapability(path) || (_events is not null && IsSecurityEvents(path));
            }

            if (defaultSchemaMetadata && schema.Id == metadata)
            {
                return IsSchemaMetadata(path);
            }

            if (defaultTypeMetadata && schema.Id == typeMetadata)
            {
                return path is "schemas"
                    or "id"
                    or "name"
                    or "description"
                    or "endpoint"
                    or "schema"
                    or "schemaExtensions"
                    or "schemaExtensions.schema"
                    or "schemaExtensions.required"
                    or "meta"
                    or "meta.location"
                    or "meta.resourceType";
            }

            // WHY: The channel of the client narrows the attributes of resource schemas; the client lists here only
            // decide the discovery schemas.
            return client is not null && (IsResourceSchema(schema) || client.CanRead(schema.Id, path));
        }

        return ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                client?.Tenant ?? "public",
                client?.Source ?? "public",
                _base,
                schema => (publicConfiguration && schema.Id == configuration)
                    || (client is not null && (IsResourceSchema(schema) || client.CanReadSchema(schema.Id))),
                CanRead,
                resourceTypes: client?.ResourceTypes ?? Catalog,
                capabilities: capabilities));
    }

    // WHY: IScimProvisioningAccessResolver declares ValueTask for this member.
    public ValueTask<ScimProvisioningAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimResourceTypeDefinition resourceType,
        ScimProvisioningOperation operation,
        string? resourceId,
        CancellationToken cancellationToken
    )
    {
        var subject = ReadSubject(caller);
        if (subject is null
            || !_clients.TryGetValue(subject, out var client)
            || !client.ResourceTypes.Contains(resourceType)
            || !client.Operations.Contains(operation.ToString()))
        {
            return ValueTask.FromResult<ScimProvisioningAccess?>(null);
        }

        var canWrite = client.HasWriteScope(caller);
        if (!canWrite
            && operation is not (ScimProvisioningOperation.Read or ScimProvisioningOperation.Search))
        {
            return ValueTask.FromResult<ScimProvisioningAccess?>(null);
        }

        var scope = new ScimProvisioningScope(client.Tenant, client.Source, client.Subject);

        // WHY: The channel of the client grants its fields. The host only withholds every write from a token
        // without the write scope, which the channel configuration cannot express.
        return ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                scope,
                _base,
                static _ => true,
                static (_, _) => true,
                canWrite
                    ? static (_, _) => true
                    : static (_, _) => false,
                new ScimSearchGrant(
                    null,
                    canWrite
                        ? client.PolicyRevision
                        : client.PolicyRevision + ".read",
                    new ScimSearchOptions
                    {
                        DefaultMethod = ScimPaginationMethod.Cursor,
                        DefaultPageSize = _limits.DefaultPageSize,
                        MaximumPageSize = _limits.MaxPageSize,
                    })
                {
                    ManagerDisplayTargets = client.ManagerDisplayTargets,
                }));
    }

    /// <summary>Registers every configured client as a channel of the reference catalog.</summary>
    internal void AddChannels(
        IServiceCollection services
    ) => services.AddScimChannels(
        new ScimResourceCatalog(Catalog),
        channels =>
        {
            channels.ServiceBase = _base;
            foreach (var client in _clients.Values)
            {
                channels.Add(client.ToChannel(_issuer));
            }

            foreach (var feed in _events?.Feeds ?? [])
            {
                channels.AddFeed(feed.Id, feed.Client);
            }
        });

    private bool IsResourceSchema(
        ScimSchemaDefinition schema
    ) => Catalog.Any(type => type.BaseSchema.Id == schema.Id
        || type.Extensions.Any(extension => extension.Schema.Id == schema.Id));

    // WHY: asyncRequest stays unset, so discovery publishes the effective mode of the mounted provider.
    private ScimServiceCapabilities CreateCapabilities(
        Client? client,
        ClaimsPrincipal caller
    ) => new(
        [
            new ScimAuthenticationScheme(
                "oauthbearertoken",
                "OAuth bearer token",
                "A token issued for this provider.",
                Primary: true),
        ],
        patch: true,
        filter: true,
        sort: true,
        changePassword: client is null
        || (client.ResourceTypes.Any(type => type.BaseSchema.Id == ScimIdentitySchemas.User.Id)
            && client.HasWriteScope(caller)
            && client.CanWrite(ScimIdentitySchemas.User.Id, "password")
            && (client.Operations.Contains(nameof(ScimProvisioningOperation.Create))
                || client.Operations.Contains(nameof(ScimProvisioningOperation.Replace))
                || client.Operations.Contains(nameof(ScimProvisioningOperation.Patch)))),
        etag: true,
        maxPageSize: _limits.MaxPageSize,
        bulkMaxOperations: _limits.BulkMaxOperations,
        bulkMaxPayloadSize: _limits.BulkMaxPayloadBytes,
        pagination: new ScimPaginationCapabilities(
            true,
            true,
            "cursor",
            _limits.DefaultPageSize,
            _limits.MaxPageSize,
            900),
        eventUris: EventUris(client));

    private static bool IsSecurityEvents(
        string path
    ) => path is "securityEvents" or "securityEvents.asyncRequest" or "securityEvents.eventUris";

    private static bool IsSchemaMetadata(
        string path
    )
    {
        if (path is "schemas"
            or "id"
            or "name"
            or "description"
            or "attributes"
            or "meta"
            or "meta.location"
            or "meta.resourceType")
        {
            return true;
        }

        if (!path.StartsWith("attributes.", StringComparison.Ordinal))
        {
            return false;
        }

        var detail = path.AsSpan("attributes.".Length);
        if (detail.StartsWith("subAttributes.", StringComparison.Ordinal))
        {
            detail = detail["subAttributes.".Length..];
        }

        return detail is "subAttributes"
            or "name"
            or "type"
            or "multiValued"
            or "description"
            or "required"
            or "canonicalValues"
            or "caseExact"
            or "mutability"
            or "returned"
            or "uniqueness"
            or "referenceTypes";
    }

    private static bool IsPublicCapability(
        string path
    ) => path is "schemas"
        or "meta"
        or "meta.resourceType"
        or "meta.location"
        or "patch"
        or "patch.supported"
        or "bulk"
        or "bulk.supported"
        or "bulk.maxOperations"
        or "bulk.maxPayloadSize"
        or "filter"
        or "filter.supported"
        or "filter.maxResults"
        or "changePassword"
        or "changePassword.supported"
        or "sort"
        or "sort.supported"
        or "etag"
        or "etag.supported"
        or "authenticationSchemes"
        or "authenticationSchemes.type"
        or "authenticationSchemes.name"
        or "authenticationSchemes.description"
        or "authenticationSchemes.primary"
        or "pagination"
        or "pagination.cursor"
        or "pagination.index"
        or "pagination.defaultPaginationMethod"
        or "pagination.defaultPageSize"
        or "pagination.maxPageSize"
        or "pagination.cursorTimeout";

    internal async Task ValidateSearchBindingsAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        var catalog = new ScimResourceCatalog(Catalog);
        foreach (var client in _clients.Values)
        {
            // WHY: A REST client searches only by its record key, which the REST route validates per request.
            if (!client.Operations.Contains(nameof(ScimProvisioningOperation.Search))
                || client.Kind != ScimChannelKind.Scim)
            {
                continue;
            }

            await ScimSearchHosting
                .ValidateAsync(
                    services,
                    new ClaimsPrincipal(Identity(client, "reference-host-configuration")),
                    catalog,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    internal ScimProvisioningScope GetEntraAdministrationScope(
        string subject
    )
    {
        if (!_clients.TryGetValue(subject, out var client)
            || client.CompatibilityProfile != ScimCompatibilityProfile.Entra)
        {
            throw new InvalidOperationException(
                "The selected reference-host binding must explicitly configure Entra compatibility.");
        }

        return new ScimProvisioningScope(client.Tenant, client.Source, "reference-host-local-administration");
    }

    private static string? ReadSubject(
        ClaimsPrincipal principal
    )
    {
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
        {
            return null;
        }

        using var subjects = principal
            .FindAll(static claim => claim.Type == "sub")
            .GetEnumerator();

        if (!subjects.MoveNext())
        {
            return null;
        }

        var claim = subjects.Current;

        return ReferenceEquals(claim.Subject, identity)
            && claim.ValueType == ClaimValueTypes.String
            && !subjects.MoveNext()
                ? claim.Value
                : null;
    }
}
