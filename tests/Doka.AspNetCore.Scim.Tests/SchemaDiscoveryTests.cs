using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Search;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Discovery;

namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests : IAsyncLifetime
{
    private WebApplication App
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync starts the test host first.");
        set;
    }

    private HttpClient Client
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync starts the test host first.");
        set;
    }

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder
            .Services
            .AddScimTestTransport()
            .AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", _ => { });

        builder.Services.AddSingleton<IScimDiscoveryAccessResolver, TestResolver>();
        builder.Services.AddScoped<IScimResourceService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<IScimProvisioningAccessResolver, ScimDeniedProvisioningResolver>();
        AddDiscoveryChannels(builder.Services);
        App = builder.Build();
        App.Use(async (http, next) =>
        {
            http.Request.Path = http.Request.Path.Value switch
            {
                "/alias/schema" => "/scim/v2/Schemas/" + ScimIdentitySchemas.User.Id,
                "/alias/type" => "/scim/v2/ResourceTypes/User",
                "/alias/escaped" => "/scim/v2/ResourceTypes/User%2FOther",
                _ => http.Request.Path,
            };

            await next();
        });

        App.UseRouting();
        App.UseAuthentication();
        App
            .MapGroup("/scim/v2")
            .MapScimDiscovery();

        App
            .MapGroup("/open")
            .MapScimDiscovery(allowAnonymousSchemas: true, allowAnonymousResourceTypes: true);

        App
            .MapGroup("/public")
            .MapScimSchemas(allowAnonymous: true);

        var resources = App.MapGroup("/directory");
        resources.MapScimIdentities();
        resources.MapScimBulk();
        App
            .MapGroup("/search-only")
            .MapScimSearch();

        await App.StartAsync(TestContext.Current.CancellationToken);
        Client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
            BaseAddress = new Uri(App.Urls.Single() + "/scim/v2/"),
        };
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAndDisposeAsync();
    }

    private Task<HttpResponseMessage> GetAsync(
        string path,
        string grant,
        CancellationToken cancellationToken
    ) => SendAsync(HttpMethod.Get, path, grant, cancellationToken);

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        string grant,
        CancellationToken cancellationToken
    ) => SendConditionalAsync(method, path, grant, null, cancellationToken);

    private async Task<HttpResponseMessage> SendConditionalAsync(
        HttpMethod method,
        string path,
        string grant,
        string? ifNoneMatch,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Add("Authorization", "Bearer " + grant);
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        return await Client.SendAsync(request, cancellationToken);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string path,
        string grant,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add("Authorization", "Bearer " + grant);

        return await client.SendAsync(request, cancellationToken);
    }

    private static HttpClient CreateClient(
        WebApplication app,
        string basePath
    )
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.BaseAddress = new Uri(app.Urls.Single() + basePath);

        return client;
    }

    private static async Task<JsonDocument> BodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static string? Text(
        JsonElement element,
        params string[] path
    )
    {
        foreach (var name in path)
        {
            element = element.GetProperty(name);
        }

        return element.GetString();
    }

    private static string? OptionalText(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;

    private static bool? OptionalBoolean(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetBoolean()
        : null;

    private static JsonElement AssertSingleNamed(
        JsonElement descriptors,
        string name
    ) => Assert.Single(descriptors.EnumerateArray(), item => Text(item, "name") == name);

    /// <summary>
    ///     Declares a channel for every tenant the test resolver binds, and runs each caller as the channel of the
    ///     tenant the resolver binds it to for the requested discovery endpoint.
    /// </summary>
    private static void AddDiscoveryChannels(
        IServiceCollection services
    )
    {
        var http = new HttpContextAccessor();
        var resolver = new TestResolver();
        services.AddHttpContextAccessor();
        services.AddScimTestChannels(
            [
                ScimResourceCatalog.Standard,
                new ScimResourceCatalog(
                [
                    new ScimResourceTypeDefinition("Office", "/Offices", s_described),
                    new ScimResourceTypeDefinition("Room", "/Rooms", s_described),
                    new ScimResourceTypeDefinition("Site", "/Sites", ScimIdentitySchemas.Group),
                    new ScimResourceTypeDefinition("Desk", "/Desks", ScimIdentitySchemas.Group),
                    new ScimResourceTypeDefinition("Annex", "/Annexes", ScimIdentitySchemas.Group),
                    new ScimResourceTypeDefinition(
                        "Employee",
                        "/Employees",
                        ScimIdentitySchemas.User,
                        [new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, true)]),
                ]),
            ],
            caller => DiscoveryTenant(resolver, caller, http.HttpContext),
            "public",
            "tenant",
            "tenant-a",
            "tenant-b",
            "tenant-c",
            "tenant-d");
    }

    private static string DiscoveryTenant(
        TestResolver resolver,
        ClaimsPrincipal caller,
        HttpContext? http
    )
    {
        // WHY: Bulk binds the inventory of the service configuration, so it runs as that tenant's channel.
        var path = http?.Request.Path.Value ?? string.Empty;
        var endpoint = path.EndsWith("/ServiceProviderConfig", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/Bulk", StringComparison.OrdinalIgnoreCase)
                ? ScimDiscoveryEndpoint.ServiceProviderConfig
                : ScimDiscoveryEndpoint.Schemas;

        // WHY: The test resolver answers synchronously, so the result is read without waiting.
        var grant = resolver.ResolveAsync(caller, endpoint, CancellationToken.None);

        return grant is { IsCompletedSuccessfully: true, Result: { } access }
            ? access.TenantId
            : "tenant";
    }

    private sealed class TestResolver : IScimDiscoveryAccessResolver
    {
        internal const string CustomId = "https://schemas.example/office%2Ffloor";
        private static readonly Uri s_serviceBase = new("https://trusted.example/scim/v2");

        private static readonly ScimSchemaRegistry s_custom = new(
        [
            new ScimSchemaDefinition(
                CustomId,
                "Office",
                [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
        ]);

        private static readonly ScimServiceCapabilities s_public = new(
            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer authentication.")],
            false,
            false,
            false,
            false,
            false,
            bulkMaxOperations: 0);

        private static readonly ScimServiceCapabilities s_enhanced = Enhanced("request");
        private static readonly ScimServiceCapabilities s_long = Enhanced("long");

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            var actor = caller.Identity?.Name;
            var access = endpoint == ScimDiscoveryEndpoint.ServiceProviderConfig
                ? ServiceProviderConfigGrant(actor)
                : ResourceGrant(actor);

            return ValueTask.FromResult(access);
        }

        private static ScimDiscoveryAccess MemberTypes(
            params ScimResourceTypeDefinition[] types
        ) => new("tenant-a", "memberships", s_serviceBase, _ => true, (_, _) => true, resourceTypes: types);

        // A Group type whose members can only be users, although the host also serves groups.
        private static ScimResourceTypeDefinition UserGroups()
        {
            var schema = ScimIdentitySchemas.Group;

            return new ScimResourceTypeDefinition(
                "Group",
                "/Groups",
                new ScimSchemaDefinition(
                    schema.Id,
                    schema.Name,
                    schema.Attributes.Select(attribute => attribute.Name == "members"
                        ? new ScimAttributeDefinition(
                            attribute.Name,
                            attribute.Type,
                            multiValued: attribute.MultiValued,
                            description: attribute.Description,
                            subAttributes: attribute.SubAttributes.Select(OnlyUsers))
                        : attribute),
                    schema.Description));

            static ScimAttributeDefinition OnlyUsers(
                ScimAttributeDefinition child
            ) => child.Name == "$ref"
                ? new ScimAttributeDefinition(
                    child.Name,
                    child.Type,
                    caseExact: child.CaseExact,
                    mutability: child.Mutability,
                    description: child.Description,
                    referenceTypes: ["User"])
                : child;
        }

        private static ScimDiscoveryAccess ServiceProviderConfigGrant(
            string? actor
        )
        {
            if (actor is "links" or "links-one" or "links-parent")
            {
                return LinkGrant(actor);
            }

            return new ScimDiscoveryAccess(
                "public",
                "default",
                s_serviceBase,
                schema => schema.Id == ScimDiscoverySchemas.ServiceProviderConfig.Id && actor != "config-schema-hidden",
                (schema, path) => schema.Id == ScimDiscoverySchemas.ServiceProviderConfig.Id
                    && actor != "deny:" + path
                    && (actor != "async-only-hidden" || path != "securityEvents.asyncRequest")
                    && (actor != "hide-event-fields" || !path.StartsWith("securityEvents.", StringComparison.Ordinal)),
                capabilities: ConfigCapabilities(actor));
        }

        private static ScimDiscoveryAccess LinkGrant(
            string actor
        )
        {
            ScimServiceCapabilities links = new(
                [
                    new ScimAuthenticationScheme(
                        "test",
                        "Test",
                        "Documentation",
                        new Uri("http://standards.example/spec"),
                        new Uri("https://docs.example/usage")),
                ],
                documentation: new Uri("help?a=1#read", UriKind.Relative));

            return new ScimDiscoveryAccess(
                "tenant",
                "source",
                s_serviceBase,
                schema => schema.Id == ScimDiscoverySchemas.ServiceProviderConfig.Id,
                (schema, path) => schema.Id == ScimDiscoverySchemas.ServiceProviderConfig.Id
                    && actor switch
                    {
                        "links-one" => path is not ("documentationUri" or "authenticationSchemes.documentationUri"),
                        "links-parent" => path != "authenticationSchemes",
                        _ => true,
                    },
                capabilities: links);
        }

        private static ScimServiceCapabilities ConfigCapabilities(
            string? actor
        ) => actor switch
        {
            "limits" => new ScimServiceCapabilities(
                [
                    new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer authentication."),
                ],
                patch: true,
                filter: true,
                sort: true,
                changePassword: true,
                etag: true,
                maxPageSize: 83,
                bulkMaxOperations: 37,
                bulkMaxPayloadSize: 65536),
            "async-only-hidden" => new ScimServiceCapabilities(
                [
                    new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer authentication."),
                ],
                asyncRequest: "request"),
            "enhanced-long" => s_long,
            "enhanced" or "hide-event-fields" => s_enhanced,
            { } grant when grant.StartsWith("deny:", StringComparison.Ordinal) => s_enhanced,
            _ => s_public,
        };

        private static ScimDiscoveryAccess? ResourceGrant(
            string? actor
        ) => actor switch
        {
            "both-floors" or "one-floor" => FloorGrant(actor),
            "custom-offices" => new ScimDiscoveryAccess(
                "tenant",
                "facilities",
                s_serviceBase,
                schema => schema.Id == ExampleId,
                (schema, path) => schema.Id != ExampleId || path != "hidden",
                registry: new ScimSchemaRegistry([s_described]),
                resourceTypes:
                [
                    new ScimResourceTypeDefinition("Office", "/Offices", s_described)
                    {
                        Id = "Office/42?rev#%2F",
                    },
                ]),
            { } name when name.StartsWith("metadata-", StringComparison.Ordinal) => MetadataGrant(
                s_serviceBase,
                name[9..]),
            "office-schemas" or "office-required-only" => new ScimDiscoveryAccess(
                "tenant-a",
                "facilities",
                s_serviceBase,
                schema => actor == "office-schemas" || schema.Id != ScimIdentitySchemas.EnterpriseUser.Id,
                (_, _) => true,
                resourceTypes:
                [
                    new ScimResourceTypeDefinition(
                        "Office",
                        "/Offices",
                        s_described,
                        [
                            new ScimSchemaExtension(s_custom.Schemas.Single(), true),
                            new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false),
                        ]) { Id = "office-type" },
                ]),
            "locations" => new ScimDiscoveryAccess(
                "tenant-a",
                "locations",
                s_serviceBase,
                _ => true,
                (_, _) => true,
                resourceTypes:
                [
                    new ScimResourceTypeDefinition("Site", "/Sites", ScimIdentitySchemas.Group)
                    {
                        Description = "An office location.",
                    },
                    new ScimResourceTypeDefinition("Desk", "/Desks", ScimIdentitySchemas.Group),
                ]),
            _ => StaffGrant(actor),
        };

        private static ScimDiscoveryAccess FloorGrant(
            string actor
        )
        {
            var room = new ScimResourceTypeDefinition("Room", "/Rooms", s_described) { Id = "East/42" };
            var annex =
                new ScimResourceTypeDefinition("Annex", "/Annexes", ScimIdentitySchemas.Group) { Id = "East%2F42" };

            return new ScimDiscoveryAccess(
                "tenant",
                "facilities",
                s_serviceBase,
                schema => actor == "both-floors" || schema.Id == ExampleId,
                (_, _) => true,
                resourceTypes: [room, annex]);
        }

        private static ScimDiscoveryAccess? StaffGrant(
            string? actor
        ) => actor switch
        {
            "hidden-location" => new ScimDiscoveryAccess(
                "tenant-a",
                "accounts",
                s_serviceBase,
                _ => true,
                (_, path) => path != "meta.location",
                resourceTypes: [ScimIdentityResourceTypes.User]),
            "hidden-description" => new ScimDiscoveryAccess(
                "tenant-a",
                "accounts",
                s_serviceBase,
                _ => true,
                (_, path) => path != "description",
                resourceTypes: [ScimIdentityResourceTypes.User]),
            "accounts" => new ScimDiscoveryAccess(
                "tenant-a",
                "accounts",
                s_serviceBase,
                schema => schema.Id == ScimIdentitySchemas.User.Id,
                (_, path) => path is not ("password" or "name.familyName"),
                resourceTypes: [ScimIdentityResourceTypes.User]),
            "memberships" => new ScimDiscoveryAccess(
                "tenant-a",
                "memberships",
                s_serviceBase,
                schema => schema.Id == ScimIdentitySchemas.Group.Id,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.Group]),
            "member-identities" => MemberTypes(ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group),
            "member-devices" => MemberTypes(
                ScimIdentityResourceTypes.User,
                ScimIdentityResourceTypes.Group,
                ScimDeviceResourceTypes.Device,
                ScimDeviceResourceTypes.EndpointApp),
            "users-only" => MemberTypes(ScimIdentityResourceTypes.User),
            "devices-only" => MemberTypes(ScimDeviceResourceTypes.Device),
            "narrow-members" => MemberTypes(ScimIdentityResourceTypes.User, UserGroups()),
            "enterprise" => new ScimDiscoveryAccess(
                "tenant-a",
                "staff",
                s_serviceBase,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.User]),
            "employees" => MemberTypes(
                new ScimResourceTypeDefinition(
                    "Employee",
                    "/Employees",
                    ScimIdentitySchemas.User,
                    [new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false)])),
            "required-private" => new ScimDiscoveryAccess(
                "tenant-d",
                "staff",
                s_serviceBase,
                schema => schema.Id == ScimIdentitySchemas.User.Id,
                (_, _) => true,
                resourceTypes:
                [
                    new ScimResourceTypeDefinition(
                        "Employee",
                        "/Employees",
                        ScimIdentitySchemas.User,
                        [new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, true)]),
                ]),
            "restricted-metadata" => new ScimDiscoveryAccess(
                "tenant-c",
                "staff",
                s_serviceBase,
                _ => true,
                (_, path) => path != "endpoint",
                resourceTypes: [ScimIdentityResourceTypes.User]),
            "custom" => new ScimDiscoveryAccess(
                "tenant-b",
                "accounts",
                s_serviceBase,
                _ => true,
                (_, _) => true,
                s_custom),
            _ => null,
        };

        private static ScimServiceCapabilities Enhanced(
            string mode
        ) => new(
            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer authentication.", Primary: true)],
            patch: true,
            filter: true,
            maxPageSize: 60,
            pagination: new ScimPaginationCapabilities(true, true, "cursor", 30, 60, null),
            asyncRequest: mode,
            eventUris: ["urn:example:event:provision"]);
    }

    private sealed class TestAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public TestAuthentication(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder
        ) : base(options, logger, encoder) { }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var value = Request.Headers.Authorization.ToString();
            if (!value.StartsWith("Bearer ", StringComparison.Ordinal))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, value[7..]), .. ScimTestTokens.Valid()],
                Scheme.Name);

            return Task.FromResult(
                AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }

        protected override Task HandleChallengeAsync(
            AuthenticationProperties properties
        )
        {
            Response.Headers.WWWAuthenticate = "Bearer";
            return base.HandleChallengeAsync(properties);
        }
    }
}
