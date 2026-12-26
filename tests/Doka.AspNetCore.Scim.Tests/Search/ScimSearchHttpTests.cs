using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Search;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests : IAsyncLifetime
{
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    private static readonly HashSet<string> s_searchFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "attributes",
        "excludedAttributes",
        "filter",
        "sortBy",
        "sortOrder",
        "startIndex",
        "count",
        "cursor",
    };

    private WebApplication? _app;
    private HttpClient? _client;

    private ScimSqliteFile? _database;

    private ScimSqliteFile Database
        => _database ?? throw new InvalidOperationException("The search host has not been started.");

    private WebApplication App => _app ?? throw new InvalidOperationException("The search host has not been started.");

    private HttpClient Client
        => _client ?? throw new InvalidOperationException("The search host has not been started.");

    public ValueTask InitializeAsync() => StartAsync(new SearchHostOptions(), TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is { } app)
        {
            await app.DisposeAsync();
        }

        if (_database is { } database)
        {
            await database.DisposeAsync();
        }
    }

    private async ValueTask StartAsync(
        SearchHostOptions options,
        CancellationToken cancellationToken
    )
    {
        _database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        if (options.RequestLineBytes is { } requestLineBytes)
        {
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestLineSize = requestLineBytes);
            builder.Services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = requestLineBytes });
        }

        RegisterServices(builder.Services, options);
        _app = builder.Build();
        App.UseResponseCompression();
        App.UseAuthentication();
        MapEndpoints(options);
        await using var scope = App.Services.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        await App.StartAsync(cancellationToken);
        _client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
            BaseAddress = new Uri(App.Urls.Single() + options.BasePath + "/"),
        };
    }

    private void RegisterServices(
        IServiceCollection services,
        SearchHostOptions options
    )
    {
        services.AddResponseCompression();
        services
            .AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, Authentication>("test", _ => { });

        services.AddSingleton<IScimDiscoveryAccessResolver, Discovery>();
        services.AddSingleton(new FixturePolicies { ServiceBase = new Uri("https://scim.example" + options.BasePath) });
        services.AddSingleton<TimeProvider>(provider => provider.GetRequiredService<FixturePolicies>());
        if (options.Clock is not null)
        {
            services.AddSingleton(options.Clock);
        }

        services.AddSingleton(
            new ScimSearchRateOptions { Client = new ScimSearchRateBudget(80, 5, TimeSpan.FromSeconds(1)) });

        if (options.Depth is { } depth)
        {
            services.AddSingleton(new ScimRequestBodyOptions { MaximumJsonDepth = depth });
        }

        services.AddSingleton<IScimProvisioningAccessResolver, Access>();
        services.AddScimTestChannels(
            options.ResourceTypes is { } types
                ? new ScimResourceCatalog(types)
                : ScimResourceCatalog.Standard,
            caller => caller.Identity?.Name == "other-tenant"
                ? "other"
                : "tenant",
            "tenant",
            "other");

        services.AddDbContext<HostContext>(context => context
            .UseSqlite(Database.ConnectionString, provider => provider.UseScim())
            .UseScimStore("Search_"));

        services.AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
        services
            .AddScimTestTransport()
            .AddScimResourceStore<HostContext>();

        if (options.ResourceService is not null)
        {
            services.AddSingleton(options.ResourceService);
        }

        services.AddSingleton(options.Protection ?? new ScimReplaceableKeyRing());
        options.ConfigureServices?.Invoke(services);
    }

    private void MapEndpoints(
        SearchHostOptions options
    )
    {
        var endpoints = App.MapGroup(options.BasePath);
        if (options.StandaloneSearch)
        {
            endpoints.MapScimSearch(resourceTypes: options.ResourceTypes);
        }
        else
        {
            endpoints.MapScimIdentities(resourceTypes: options.ResourceTypes);
        }

        endpoints.MapScimDiscovery();
    }

    private async Task CreateAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            "Users",
            "alice",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = name,
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();
    }

    private Task<HttpResponseMessage> SendAsync(
        string path,
        string principal,
        CancellationToken cancellationToken
    ) => SendAsync(path, principal, null, null, cancellationToken);

    private Task<HttpResponseMessage> SendAsync(
        string path,
        string principal,
        JsonObject? document,
        CancellationToken cancellationToken
    ) => SendAsync(path, principal, document, null, cancellationToken);

    private async Task<HttpResponseMessage> SendAsync(
        string path,
        string principal,
        JsonObject? document,
        HttpMethod? method,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            method
            ?? (document is null
                ? HttpMethod.Get
                : HttpMethod.Post),
            new Uri(path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", principal);
        if (document is not null)
        {
            request.Content = new StringContent(document.ToJsonString(), Encoding.UTF8, "application/scim+json");
        }

        return await Client.SendAsync(request, cancellationToken);
    }

    /// <summary>Throws when an arranged request did not end with the expected status.</summary>
    private static void RequireStatus(
        HttpResponseMessage response,
        HttpStatusCode expected
    )
    {
        if (response.StatusCode != expected)
        {
            throw new InvalidOperationException(
                "The arranged request ended with " + response.StatusCode + " instead of " + expected + ".");
        }
    }

    private static async Task<JsonObject> BodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    ) => Assert
        .IsType<JsonNode>(
            JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken)),
            exactMatch: false)
        .AsObject();

    private sealed class InvalidResultFixture : IScimSearchConsistency
    {
        private readonly string _fault;
        private readonly IServiceScopeFactory _scopes;

        public InvalidResultFixture(
            IServiceScopeFactory scopes,
            string fault
        )
        {
            _scopes = scopes;
            _fault = fault;
        }

        public string ContractId => _fault;

        public Task<ScimIdentityPage> SearchAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => SearchAsync(requests.Single(), cancellationToken);

        public async Task<ScimIdentityPage> SearchAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        )
        {
            await using var scope = _scopes.CreateAsyncScope();
            var page = await scope
                .ServiceProvider
                .GetRequiredService<IScimIdentitySearch>()
                .SearchAsync(
                    request with
                    {
                        Count = _fault == "overfull"
                            ? 2
                            : request.Count,
                    },
                    cancellationToken);

            ChangePolicies(scope.ServiceProvider.GetRequiredService<FixturePolicies>(), request);

            return IdentityFault(page) ?? SnapshotFault(page) ?? CountFault(page);
        }

        /// <summary>Changes the field policy, the manager display or the search grant during the search.</summary>
        private void ChangePolicies(
            FixturePolicies policies,
            ScimIdentitySearchRequest request
        )
        {
            if (_fault == "change-fields-on-continuation"
                && request.After is not null)
            {
                policies.Revision = "restricted-fields";
            }

            if (_fault == "revoke-manager"
                || (_fault == "revoke-manager-on-continuation" && request.After is not null))
            {
                policies.ManagerTargets = new ScimManagerDisplayTargets([]);
            }

            if (_fault == "revoke")
            {
                policies.SnapshotAccessRevoked = true;
            }
        }

        /// <summary>Duplicates a row or gives it a missing, empty, reserved or path-like id.</summary>
        private ScimIdentityPage? IdentityFault(
            ScimIdentityPage page
        )
        {
            if (_fault == "duplicate-id")
            {
                return page with
                {
                    Resources = [page.Resources[0], page.Resources[0]],
                    Snapshots =
                    [
                        Assert
                            .IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false)[0],
                        page.Snapshots[0],
                    ],
                };
            }

            if (_fault == "missing-row-id")
            {
                return page with { Resources = [page.Resources[0] with { Id = null! }] };
            }

            if (_fault is not ("empty-id" or "reserved-id" or "parent-segment-id" or "backslash-id"))
            {
                return null;
            }

            var snapshot = Assert
                .IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false)
                .Single();

            var resource = Assert.IsType<JsonObject>(JsonObject.Create(snapshot.Resource), exactMatch: false);
            var id = _fault switch
            {
                "reserved-id" => "customer-bulkId-suffix",
                "parent-segment-id" => "..",
                "backslash-id" => @"team\member",
                _ => string.Empty,
            };

            resource["id"] = id;

            return page with
            {
                Resources = [page.Resources[0] with { Id = id }],
                Snapshots = [snapshot with { Resource = JsonSerializer.SerializeToElement(resource) }],
            };
        }

        /// <summary>Corrupts a value, the type, the schemas or the id spelling of the snapshot.</summary>
        private ScimIdentityPage? SnapshotFault(
            ScimIdentityPage page
        )
        {
            if (_fault is not ("invalid-certificate"
                or "invalid-created"
                or "invalid-profile-url"
                or "different-type"
                or "different-base-schema"
                or "additional-unregistered-schema"
                or "ambiguous-snapshot-id"))
            {
                return null;
            }

            var snapshot = Assert
                .IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false)
                .Single();

            var resource = Assert.IsType<JsonObject>(JsonObject.Create(snapshot.Resource), exactMatch: false);
            switch (_fault)
            {
                case "ambiguous-snapshot-id":
                    resource["ID"] = "other";
                    break;
                case "invalid-certificate":
                    resource["x509Certificates"] = new JsonArray(new JsonObject { ["value"] = "/w==" });
                    break;
                case "invalid-created":
                    Assert
                        .IsType<JsonNode>(resource["meta"], exactMatch: false)["created"] = "2025-02-29T00:00:00Z";

                    break;
                case "invalid-profile-url":
                    resource["profileUrl"] = "not a URI";
                    break;
                case "different-type":
                    Assert
                        .IsType<JsonNode>(resource["meta"], exactMatch: false)["resourceType"] = "Employee";

                    break;
                case "different-base-schema":
                    resource["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id);
                    break;
                default:
                    Assert
                        .IsType<JsonNode>(resource["schemas"], exactMatch: false)
                        .AsArray()
                        .Add(ScimIdentitySchemas.Group.Id);

                    break;
            }

            return page with
            {
                Snapshots = [snapshot with { Resource = JsonSerializer.SerializeToElement(resource) }],
            };
        }

        /// <summary>
        /// Withholds, negates, misstates or unauthorizedly estimates the total, or drops the next link.
        /// </summary>
        private ScimIdentityPage CountFault(
            ScimIdentityPage page
        ) => _fault switch
        {
            "unknown" => page with
            {
                TotalResults = null,
                CountEvidence = ScimSearchTotal.NotEstimable("qualified-view-contract"),
            },
            "negative" => page with { TotalResults = -1 },
            "wrong-count" => page with { TotalResults = 0 },
            "missing-next" => page with { Next = null },
            "unexpected-next" => page with { TotalResults = page.Resources.Count },
            "unauthorized-estimate" => page with { CountEvidence = ScimSearchTotal.Estimated(2, "wrong-scope") },
            _ => page,
        };
    }

    private sealed class SnapshotFixture : IScimSearchConsistency
    {
        private readonly IServiceScopeFactory _scopes;

        private ScimIdentityPage? _frozen;

        public SnapshotFixture(
            IServiceScopeFactory scopes
        )
        {
            _scopes = scopes;
        }

        public string ContractId => "fixed-fixture-ten-resources-v1";

        public Task<ScimIdentityPage> SearchAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => SearchAsync(requests.Single(), cancellationToken);

        public async Task<ScimIdentityPage> SearchAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        )
        {
            if (_frozen is null)
            {
                await using var scope = _scopes.CreateAsyncScope();
                _frozen = await scope
                    .ServiceProvider
                    .GetRequiredService<IScimIdentitySearch>()
                    .SearchAsync(request with { Count = 10 }, cancellationToken);

                if (_frozen.Next is not null)
                {
                    throw new InvalidOperationException("The fixed fixture holds more than ten resources.");
                }
            }

            var frozen = _frozen;
            var visible = Enumerable
                .Range(0, frozen.Resources.Count)
                .Where(index => request.AllowedIds?.Contains(frozen.Resources[index].Id) != false)
                .ToArray();

            var start = 0;
            if (request.After is { } after)
            {
                if (after.ViewState != ContractId)
                {
                    throw new InvalidOperationException("The continuation was issued for another search contract.");
                }

                start = Array.FindIndex(visible, index => frozen.Resources[index].Id == after.IdKey) + 1;
            }

            var selected = visible
                .Skip(start)
                .Take(request.Count)
                .ToArray();

            var positions = selected
                .Select(index => new ScimSearchPosition(null, frozen.Resources[index].Id, ContractId))
                .ToArray();

            return new ScimIdentityPage(
                selected
                    .Select(index => frozen.Resources[index])
                    .ToArray(),
                visible.Length,
                start + selected.Length < visible.Length
                    ? positions[^1]
                    : null,
                null,
                selected
                    .Select(index => Assert
                        .IsType<IReadOnlyList<ScimResourceSnapshot>>(frozen.Snapshots, exactMatch: false)[index])
                    .ToArray(),
                positions);
        }
    }

    private sealed class Estimator : IScimSearchTotalEstimator
    {
        private readonly string _mode;

        public Estimator(
            string mode
        )
        {
            _mode = mode;
        }

        public string ContractId => _mode;

        public Task<ScimSearchTotal> EstimateAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        )
        {
            if (requests[0].After is not null
                || requests[0].StartIndex != 1)
            {
                throw new InvalidOperationException("The estimate was asked for a page other than the first one.");
            }

            return Task.FromResult(
                _mode == "estimated"
                    ? ScimSearchTotal.Estimated(42, "fixture")
                    : ScimSearchTotal.NotEstimable("fixture"));
        }
    }

    private sealed class SearchHostOptions
    {
        internal int? Depth { get; init; }
        internal TimeProvider? Clock { get; init; }
        internal IDataProtectionProvider? Protection { get; init; }
        internal ScimResourceTypeDefinition[]? ResourceTypes { get; init; }
        internal IScimResourceService? ResourceService { get; init; }
        internal string BasePath { get; init; } = "/scim";
        internal int? RequestLineBytes { get; init; }
        internal Action<IServiceCollection>? ConfigureServices { get; init; }
        internal bool StandaloneSearch { get; init; }
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }
    }

    private sealed class CursorClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Discovery : IScimDiscoveryAccessResolver
    {
        private readonly FixturePolicies _policies;

        public Discovery(
            FixturePolicies policies
        )
        {
            _policies = policies;
        }

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            var name = caller.Identities.FirstOrDefault(identity => identity.IsAuthenticated)
                ?.Name;

            if (name is not ("cap-wire" or "cap-time" or "forbidden" or "empty-catalog"))
            {
                return ValueTask.FromResult<ScimDiscoveryAccess?>(null);
            }

            var hiddenField = _policies.HiddenDiscoveryPath;

            return ValueTask.FromResult<ScimDiscoveryAccess?>(
                new ScimDiscoveryAccess(
                    "tenant",
                    _policies.DiscoverySource,
                    _policies.ServiceBase,
                    schema => !_policies.HideGroupSchema || schema.Id != ScimIdentitySchemas.Group.Id,
                    (_, path) => path != hiddenField,
                    resourceTypes: name switch
                    {
                        "empty-catalog" => [],
                        "cap-time" => [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group],
                        _ => [ScimIdentityResourceTypes.User],
                    },
                    capabilities: _policies.DiscoveryCapabilities
                    ?? new ScimServiceCapabilities(
                        [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer token.")],
                        filter: true,
                        sort: false,
                        pagination: new ScimPaginationCapabilities(
                            _policies.ServiceCursor,
                            _policies.ServiceIndex,
                            _policies.ServiceCursor
                                ? "cursor"
                                : "index",
                            null,
                            1000,
                            _policies is { PublishTimeout: true, ServiceCursor: true }
                                ? 900
                                : null))));
        }
    }

    private sealed class FixturePolicies : TimeProvider
    {
        internal required Uri ServiceBase { get; set; }
        internal ScimServiceCapabilities? DiscoveryCapabilities { get; set; }
        internal string? GroupEntraSource { get; set; }
        internal bool DenyGroupIdentity { get; set; }
        internal bool HideGroupSchema { get; set; }
        internal string DiscoverySource { get; set; } = "source";
        internal string? RebindDuringGroupSearch { get; set; }
        internal string? HideDuringGroupSearch { get; set; }
        internal string? HiddenDiscoveryPath { get; set; }
        internal TimeSpan ClockOffset { get; set; }
        internal TimeSpan UserLifetime { get; set; } = TimeSpan.FromMinutes(15);
        internal TimeSpan GroupLifetime { get; set; } = TimeSpan.FromMinutes(15);
        internal bool PublishTimeout { get; set; } = true;
        internal bool ServiceCursor { get; set; } = true;
        internal bool ServiceIndex { get; set; } = true;
        internal int? RequestTargetBytes { get; set; }
        internal int? GroupRequestTargetBytes { get; set; }
        internal int GroupCursorBytes { get; set; } = 2048;
        internal bool GroupReferenceOnly { get; set; }
        internal ScimFilterLimits FilterLimits { get; set; } = new();
        internal int PageByteTarget { get; set; } = 10485760;
        internal int? GroupMaximumPageSize { get; set; }
        internal int MaximumPageSize { get; set; } = 1000;
        internal ScimPaginationMethod? GrantDefault { get; set; }
        internal bool UserHasOffset { get; set; } = true;
        internal bool UserHasCursor { get; set; } = true;
        internal bool GroupHasCursor { get; set; } = true;
        internal HashSet<string> Restricted { get; } = new(StringComparer.Ordinal);
        internal ScimManagerDisplayTargets? ManagerTargets { get; set; }
        internal bool SnapshotAccessRevoked { get; set; }
        internal IScimSearchConsistency? View { get; set; }
        internal string[]? Allowed { get; set; }
        internal ScimPaginationMethod? Mixed { get; set; }
        internal bool DefaultDescending { get; set; } = true;
        internal string Revision { get; set; } = "initial";

        // WHY: The host search rate budget refills from this clock between requests, so it follows the system time
        // and the cursor expiry cases move it only by ClockOffset.
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + ClockOffset;
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private readonly FixturePolicies _policies;

        public Access(
            FixturePolicies policies
        )
        {
            _policies = policies;
        }

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            var name = caller.Identities.FirstOrDefault(identity => identity.IsAuthenticated)
                ?.Name;

            if (IsDenied(name, resourceType))
            {
                return ValueTask.FromResult<ScimProvisioningAccess?>(null);
            }

            var known = name ?? throw new InvalidOperationException("A denied caller passed the check.");
            ObserveGroupSearch(operation, resourceType);

            return ValueTask.FromResult<ScimProvisioningAccess?>(
                new ScimProvisioningAccess(
                    Restrict(known, Scope(known, resourceType)),
                    _policies.ServiceBase,
                    _ => true,
                    (schema, field) => known != "objectfields"
                        || resourceId is null
                        || !_policies.Restricted.Contains(resourceId)
                        || AllowsObjectField(schema, field),
                    (_, _) => true,
                    Grant(known, resourceType)));
        }

        private static bool AllowsObjectField(
            string schema,
            string path
        ) => path != "displayName";

        /// <summary>Hides the badge schema, the badge or its code from the callers that may not read them.</summary>
        private static ScimProvisioningScope RestrictNested(
            string name,
            ScimProvisioningScope scope
        )
        {
            if (name == "nested-schema-denied")
            {
                scope = scope.WithSchemaReadPolicy(schema => schema != BadgeSchema);
            }

            if (name is "nested-child-denied" or "nested-parent-denied")
            {
                var withheld = name == "nested-child-denied"
                    ? "badge.code"
                    : "badge";

                scope = scope.WithReadPolicy((schema, field) => schema != BadgeSchema || field != withheld);
            }

            return scope;
        }

        private bool IsDenied(
            string? name,
            ScimResourceTypeDefinition resourceType
        ) => name is null or "forbidden" or "empty-catalog"
            || (name == "snapshot" && _policies.SnapshotAccessRevoked)
            || (resourceType.Name != "User"
                && !(resourceType.Name == "Group" && name == "objectfields")
                && name is not ("all"
                    or "cap-time"
                    or "nested-child-denied"
                    or "nested-parent-denied"
                    or "nested-schema-denied"));

        /// <summary>Applies the changes some cases make while the group search grant is resolved.</summary>
        private void ObserveGroupSearch(
            ScimProvisioningOperation operation,
            ScimResourceTypeDefinition resourceType
        )
        {
            if (operation != ScimProvisioningOperation.Search
                || resourceType.Name != "Group")
            {
                return;
            }

            if (_policies.RebindDuringGroupSearch is { } sourceId)
            {
                _policies.DiscoverySource = sourceId;
            }

            if (_policies.HideDuringGroupSearch is { } hidden)
            {
                _policies.HiddenDiscoveryPath = hidden;
            }
        }

        private ScimProvisioningScope Scope(
            string name,
            ScimResourceTypeDefinition resourceType
        )
        {
            var scope = name == "cap-time" && resourceType.Name == "Group" && _policies.GroupEntraSource is { } source
                ? new ScimProvisioningScope("tenant", source, name).WithEntraConnection("inactive")
                : new ScimProvisioningScope(
                    name == "other-tenant"
                        ? "other"
                        : "tenant",
                    name == "csv-source"
                        ? "csv"
                        : "source",
                    name);

            return _policies.DenyGroupIdentity && resourceType.Name == "Group"
                ? scope.WithReadPolicy((_, field) => field != "id")
                : scope;
        }

        /// <summary>Applies the read policies the named caller stands for.</summary>
        private ScimProvisioningScope Restrict(
            string name,
            ScimProvisioningScope scope
        )
        {
            scope = RestrictNested(name, scope);
            if (name == "snapshot"
                && _policies.Revision == "restricted-fields")
            {
                scope = scope.WithReadPolicy((_, field) => field != "userName");
            }

            if (name == "scope-restricted")
            {
                scope = scope
                    .WithSchemaReadPolicy(schema => schema != ScimIdentitySchemas.EnterpriseUser.Id)
                    .WithReadPolicy((_, field)
                        => field is not ("displayName"
                            or "name.givenName"
                            or "meta.version"
                            or "meta.created"
                            or "meta.resourceType"));
            }

            if (name == "department-restricted")
            {
                scope = scope.WithReadPolicy((schema, field)
                    => schema != ScimIdentitySchemas.EnterpriseUser.Id || field != "department");
            }

            if (name is "meta-location-only" or "meta-no-children")
            {
                scope = scope.WithReadPolicy((_, field) => !field.StartsWith("meta.", StringComparison.Ordinal)
                    || (name == "meta-location-only" && field == "meta.location"));
            }

            return scope;
        }

        private ScimSearchGrant Grant(
            string name,
            ScimResourceTypeDefinition resourceType
        )
        {
            var profiles = name == "objectfields"
                ? new[] { new ScimSearchFieldProfile("limited-v1", _policies.Restricted, _ => true, AllowsObjectField) }
                : [];

            return new ScimSearchGrant(
                name == "empty"
                    ? []
                    : name == "retain"
                        ? _policies.Allowed
                        : null,
                name is "retain" or "snapshot"
                    ? _policies.Revision
                    : "revision",
                Options(name, resourceType),
                profiles)
            {
                MaximumRequestTargetBytes = resourceType.Name == "Group"
                    ? _policies.GroupRequestTargetBytes ?? _policies.RequestTargetBytes
                    : _policies.RequestTargetBytes,
                RestrictsUriFilter = name == "privacy"
                    ? (path, _) => path.Attribute == "externalId"
                        || path is { Attribute: "roles", SubAttribute: "value" }
                    : null,
                MaximumCursorBytes = resourceType.Name == "Group"
                    ? _policies.GroupCursorBytes
                    : 2048,
                ReferenceOnly =
                    name is "reference" or "tiny" || (resourceType.Name == "Group" && _policies.GroupReferenceOnly),
                ManagerDisplayTargets = _policies.ManagerTargets,
                Consistency = name == "snapshot"
                    ? _policies.View
                    : null,
                RetainAfterAuthorizationChange = name == "retain",
                CursorEstimator = name is "estimated" or "unknown" or "required"
                    ? new Estimator(name)
                    : null,
            };
        }

        private ScimSearchOptions Options(
            string name,
            ScimResourceTypeDefinition resourceType
        )
        {
            var pageLimit = resourceType.Name == "Group"
                ? _policies.GroupMaximumPageSize ?? _policies.MaximumPageSize
                : _policies.MaximumPageSize;

            return new ScimSearchOptions
            {
                FilterLimits = _policies.FilterLimits,
                DefaultMethod = _policies.GrantDefault,
                AllowIdenticalDuplicates = name == "duplicates",
                MixedMethodPreference = _policies.Mixed,
                DefaultPageSize = name is "reference" or "inline-count"
                    ? 1
                    : Math.Min(100, pageLimit),
                MaximumPageSize = pageLimit,
                AllowOffset = resourceType.Name != "User" || _policies.UserHasOffset,
                AllowCursor = resourceType.Name == "Group"
                    ? _policies.GroupHasCursor
                    : _policies.UserHasCursor,
                CursorLifetime = resourceType.Name == "User"
                    ? _policies.UserLifetime
                    : _policies.GroupLifetime,
                BodyPrecedenceFields = name == "body-priority"
                    ? s_searchFields
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                DefaultSortBy = name == "ordering"
                    ? "userName"
                    : null,
                DefaultSortDescending = name == "ordering" && _policies.DefaultDescending,
                PageByteTarget = name == "tiny"
                    ? 1
                    : _policies.PageByteTarget,
                RequireCursorTotal = name == "required",
                AllowPreviousCursor = name != "forward",
                MaximumMatchingResources = name == "bounded"
                    ? 1
                    : null,
                AllowFilter = name is not ("unfiltered" or "cap-wire"),
                AllowSort = name != "unsorted",
            };
        }
    }

    private sealed class Authentication : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public Authentication(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder
        ) : base(options, logger, encoder) { }

        /// <summary>Names the bearer scheme, which the provider requires of an anonymous caller's answer.</summary>
        protected override Task HandleChallengeAsync(
            AuthenticationProperties properties
        )
        {
            Response.Headers.WWWAuthenticate = "Bearer";
            return base.HandleChallengeAsync(properties);
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var credential = Request
                .Headers
                .Authorization
                .ToString()[7..];

            var composite = credential == "composite-cap-wire";
            var authenticated = new ClaimsIdentity(
                [
                    new Claim(
                        ClaimTypes.Name,
                        composite
                            ? "cap-wire"
                            : credential),
                    .. ScimTestTokens.Valid(),
                ],
                Scheme.Name);

            var principal = composite
                ? new ClaimsPrincipal([new ClaimsIdentity(), authenticated])
                : new ClaimsPrincipal(authenticated);

            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
