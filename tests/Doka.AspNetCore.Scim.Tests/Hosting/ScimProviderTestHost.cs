using System.Linq.Expressions;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Starts the complete provider below <c>/scim/v2</c> as a host maps it without optional settings.</summary>
internal sealed class ScimProviderTestHost : IAsyncDisposable
{
    internal const string BasePath = "/scim/v2";
    internal const string ErrorSchema = "urn:ietf:params:scim:api:messages:2.0:Error";
    internal const string EnterpriseSchema = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private readonly WebApplication _app;
    private readonly HttpClient _client;
    private readonly bool _ownsDatabase;

    private ScimProviderTestHost(
        WebApplication app,
        ScimSqliteFile database,
        bool ownsDatabase,
        Version version
    )
    {
        _app = app;
        Database = database;
        _ownsDatabase = ownsDatabase;
        _client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
            BaseAddress = new Uri(app.Urls.Single()),
            DefaultRequestVersion = version,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
    }

    internal IServiceProvider Services => _app.Services;

    /// <summary>The listener address, for clients that frame requests themselves.</summary>
    internal Uri Address => Assert.IsType<Uri>(_client.BaseAddress, exactMatch: false);

    internal HttpClient Client => _client;

    /// <summary>The database file, which a second instance of the host can share.</summary>
    internal ScimSqliteFile Database { get; }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        if (_ownsDatabase)
        {
            await Database.DisposeAsync();
        }
    }

    internal static async Task<ScimProviderTestHost> StartAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken,
        Action<RouteGroupBuilder>? mapHostRoutes = null
    )
    {
        var database = policy.SharedDatabase ?? await ScimSqliteFile.CreateAsync(cancellationToken);
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        ConfigureHost(builder, policy, database.ConnectionString);
        var app = builder.Build();
        try
        {
            MapRoutes(app, policy, mapHostRoutes);
            await using (var scope = app.Services.CreateAsyncScope())
            {
                await scope
                    .ServiceProvider
                    .GetRequiredService<HostContext>()
                    .Database
                    .EnsureCreatedAsync(cancellationToken);
            }

            await app.StartAsync(cancellationToken);

            return new ScimProviderTestHost(
                app,
                database,
                policy.SharedDatabase is null,
                policy.Protocols == HttpProtocols.Http2
                    ? HttpVersion.Version20
                    : HttpVersion.Version11);
        }
        catch
        {
            await app.StopAndDisposeAsync();
            if (policy.SharedDatabase is null)
            {
                await database.DisposeAsync();
            }

            throw;
        }
    }

    private static void ConfigureHost(
        WebApplicationBuilder builder,
        ScimProviderTestPolicy policy,
        string connection
    )
    {
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        if (policy.KestrelLimits is { } kestrelLimits)
        {
            builder.WebHost.UseScimKestrelHosting(kestrelLimits);
        }

        if (policy.Protocols is { } protocols)
        {
            builder.WebHost.ConfigureKestrel(options
                => options.ConfigureEndpointDefaults(listen => listen.Protocols = protocols));
        }

        switch (policy.Authentication)
        {
            case ScimTestAuthentication.Scheme or ScimTestAuthentication.SchemeWithoutMiddleware:
                builder
                    .Services
                    .AddAuthentication("test")
                    .AddScheme<AuthenticationSchemeOptions, ScimTestBearerAuthentication>("test", _ => { });

                break;
            case ScimTestAuthentication.SchemeWithoutDefault:
                builder
                    .Services
                    .AddAuthentication()
                    .AddScheme<AuthenticationSchemeOptions, ScimTestBearerAuthentication>("test", _ => { });

                break;
            case ScimTestAuthentication.TwoSchemesWithoutDefault:
                builder
                    .Services
                    .AddAuthentication()
                    .AddScheme<AuthenticationSchemeOptions, ScimTestBearerAuthentication>("first", _ => { })
                    .AddScheme<AuthenticationSchemeOptions, ScimTestBearerAuthentication>("second", _ => { });

                break;
            case ScimTestAuthentication.ServicesWithoutScheme:
                builder.Services.AddAuthentication();

                break;
            case ScimTestAuthentication.RedirectingCookie:
                builder
                    .Services
                    .AddAuthentication("cookie")
                    .AddCookie("cookie");

                break;
            case ScimTestAuthentication.ChallengeWithoutHeader:
                builder
                    .Services
                    .AddAuthentication("bare")
                    .AddScheme<AuthenticationSchemeOptions, ScimTestBareChallengeAuthentication>("bare", _ => { });

                break;
        }

        if (policy.TransportConfirmed)
        {
            builder.Services.AddScimTestTransport();
        }

        builder.Services.AddSingleton(policy);
        if (policy.SearchRate is { } searchRate)
        {
            builder.Services.AddSingleton(searchRate);
        }

        if (policy.BulkOptions is { } bulkOptions)
        {
            builder.Services.AddSingleton(bulkOptions);
        }

        builder.Services.AddSingleton<IScimDiscoveryAccessResolver, DiscoveryResolver>();
        builder.Services.AddSingleton<IScimProvisioningAccessResolver, ProvisioningResolver>();
        var catalog = policy.MountedTypes is { } mounted
            ? new ScimResourceCatalog(mounted)
            : ScimResourceCatalog.Standard;

        builder.Services.AddScimChannels(
            catalog,
            channels =>
            {
                channels.ServiceBase = ScimProviderTestPolicy.ServiceBase;
                foreach (var channel in ScimTestChannels.PerTenant(
                    policy.ChannelTenants,
                    catalog,
                    policy.ChannelGrant ?? ScimTestChannels.Full))
                {
                    channels.Add(channel);
                }

                foreach (var channel in policy.ExtraChannels?.Invoke(catalog) ?? [])
                {
                    channels.Add(channel);
                }
            });

        builder.Services.AddSingleton<IScimChannelResolver>(new ChannelResolver(policy));
        if (policy.ProviderServices)
        {
            builder.Services.AddScimProvider();
        }

        builder.Services.AddSingleton<IDataProtectionProvider>(new ScimReplaceableKeyRing());
        builder.Services.AddDbContext<HostContext>(options =>
        {
            options
                .UseSqlite(connection, provider => provider.UseScim())
                .UseScimStore("Host_")
                .UseQueryTrackingBehavior(policy.QueryTracking)
                .AddInterceptors(policy.Interceptors);

            if (policy.TextOrder is { } order)
            {
                options.UseScimTextOrder(order);
            }
        });

        builder.Services.AddScimResourceStore<HostContext>();
        if (policy.DeliveryProfile is { } deliveryProfile)
        {
            builder.Services.AddScoped<IScimResourceMapping<HostContext>>(_
                => new ScimDeliveryMapping<HostContext>(deliveryProfile));
        }

        if (policy.Mapped is { } mapped)
        {
            builder.Services.AddScoped<IScimResourceMapping<HostContext>>(_ => new HostMapping(mapped));
        }

        policy.ConfigureServices?.Invoke(builder.Services);
        if (policy.Log is { } log)
        {
            builder.Logging.AddProvider(log);

            // WHY: Kestrel reports a connection closed for the minimum data rate only at Debug level.
            builder.Logging.AddFilter<ScimTestLog>("Microsoft.AspNetCore.Server.Kestrel.BadRequests", LogLevel.Debug);
        }
    }

    private static void MapRoutes(
        WebApplication app,
        ScimProviderTestPolicy policy,
        Action<RouteGroupBuilder>? mapHostRoutes
    )
    {
        if (policy.Handshake is { } handshake)
        {
            app.Use((http, next) =>
            {
                http.Features.Set(ScimTestTlsHandshake.For(handshake));

                return next(http);
            });
        }

        if (policy.TransportSecurity)
        {
            app.UseScimTransportSecurity();
        }

        if (policy.Authentication is ScimTestAuthentication.Scheme or ScimTestAuthentication.SchemeWithoutDefault)
        {
            app.UseAuthentication();
        }

        var group = app.MapGroup(BasePath);
        if (policy.EndpointConvention is { } convention)
        {
            ((IEndpointConventionBuilder)group).Add(convention);
        }

        if (policy.Mapping == ScimTestMapping.Provider)
        {
            if (policy.MaxBodyBytes is { } maxBodyBytes)
            {
                group.MapScimProvider(policy.MountedTypes, maxBodyBytes);
            }
            else
            {
                group.MapScimProvider(policy.MountedTypes);
            }
        }
        else
        {
            group.MapScimDiscovery();
            if (policy.Mapping == ScimTestMapping.DiscoveryAndResources)
            {
                group.MapScimIdentities();
            }
        }

        foreach (var basePath in policy.AdditionalBasePaths)
        {
            app
                .MapGroup(basePath)
                .MapScimProvider(policy.MountedTypes);
        }

        mapHostRoutes?.Invoke(group);
    }

    internal async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        CancellationToken cancellationToken,
        string? json = null,
        bool authenticated = true
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(BasePath + path, UriKind.Relative));
        request.Version = _client.DefaultRequestVersion;
        request.VersionPolicy = _client.DefaultVersionPolicy;

        if (authenticated)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");
        }

        return await _client.SendAsync(request, cancellationToken);
    }

    /// <summary>
    /// Sends a request and returns its status and its JSON body, or an undefined body when it is empty.
    /// </summary>
    internal async Task<(HttpStatusCode Status, JsonElement Body)> AnswerAsync(
        HttpMethod method,
        string path,
        CancellationToken cancellationToken,
        string? json = null
    )
    {
        using var response = await SendAsync(method, path, cancellationToken, json);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (body.Length == 0)
        {
            return (response.StatusCode, default);
        }

        using var document = JsonDocument.Parse(body);

        return (response.StatusCode, document.RootElement.Clone());
    }

    /// <summary>Sends a request whose arrangement needs the given status and returns its JSON body.</summary>
    internal async Task<JsonElement> ReadAsync(
        HttpMethod method,
        string path,
        HttpStatusCode expected,
        CancellationToken cancellationToken,
        string? json = null
    )
    {
        using var response = await SendAsync(method, path, cancellationToken, json);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode != expected)
        {
            throw new InvalidOperationException(
                $"Expected HTTP {(int)expected} for {method} {path}, received {(int)response.StatusCode}: {body}");
        }

        using var document = JsonDocument.Parse(body);

        return document.RootElement.Clone();
    }

    internal Task<JsonElement> CreateUserAsync(
        string userName,
        CancellationToken cancellationToken,
        string additionalMembers = ""
    ) => ReadAsync(
        HttpMethod.Post,
        "/Users",
        HttpStatusCode.Created,
        cancellationToken,
        $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}"{{additionalMembers}}}
        """);

    /// <summary>
    ///     Activates the Entra profile for a connection of the test inventory; the host must register an
    /// <see cref="IScimEntraProfileAuthority" /> that lets the "administrator" manage it.
    /// </summary>
    internal async Task ActivateEntraAsync(
        string connectionId,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var change = await scope
            .ServiceProvider
            .GetRequiredService<EfScimEntraProfiles<HostContext>>()
            .ChangeAsync(
                new ScimProvisioningScope(
                    ScimProviderTestPolicy.TenantId,
                    ScimProviderTestPolicy.SourceId,
                    "administrator"),
                connectionId,
                0,
                true,
                cancellationToken);

        if (!change.Accepted)
        {
            throw new InvalidOperationException("The Entra profile was not activated.");
        }
    }

    /// <summary>Checks a candidate password against the stored verifier of every user that has one.</summary>
    internal async Task<bool[]> VerifyPasswordsAsync(
        string candidate,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var stored = await scope
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimUser>()
            .Select(user => user.PasswordVerifier)
            .ToListAsync(cancellationToken);

        var verifiers = stored
            .OfType<ScimPasswordVerifier>()
            .ToArray();

        var processor = scope.ServiceProvider.GetRequiredService<ScimCredentialProcessor>();
        var connection = new ScimProvisioningScope(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "client");

        List<bool> accepted = [];
        foreach (var verifier in verifiers)
        {
            accepted.Add(await processor.VerifyAsync(connection, verifier, candidate.AsMemory(), cancellationToken));
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return accepted.ToArray();
    }

    internal Task<int> CountAsync<TEntity>(
        CancellationToken cancellationToken
    )
        where TEntity : class => CountAsync<TEntity>(_ => true, cancellationToken);

    internal async Task<int> CountAsync<TEntity>(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        await using var scope = _app.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<TEntity>()
            .CountAsync(predicate, cancellationToken);
    }

    /// <summary>Gets the host's own data context of a scope, which the store shares as the unit of work.</summary>
    internal static DbContext HostData(
        IServiceProvider services
    ) => services.GetRequiredService<HostContext>();

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }
    }

    private sealed class HostMapping : IScimResourceMapping<HostContext>
    {
        private readonly Action _mapped;

        public HostMapping(
            Action mapped
        )
        {
            _mapped = mapped;
        }

        public Task StageAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            _mapped();

            return Task.CompletedTask;
        }
    }

    private sealed class DiscoveryResolver : IScimDiscoveryAccessResolver
    {
        private readonly ScimProviderTestPolicy _policy;

        public DiscoveryResolver(
            ScimProviderTestPolicy policy
        )
        {
            _policy = policy;
        }

        public async ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            if (_policy.BeforeDiscovery is { } before)
            {
                await before(endpoint, cancellationToken);
            }

            return _policy.DeniedDiscovery.Contains(endpoint)
                ? null
                : new ScimDiscoveryAccess(
                    _policy.ConnectionOf(caller)
                        .TenantId,
                    _policy.ConnectionOf(caller)
                        .SourceId,
                    ScimProviderTestPolicy.ServiceBase,
                    _ => true,
                    (_, _) => true,
                    _policy.DiscoveryRegistry,
                    _policy.DiscoveryTypes,
                    _policy.Capabilities);
        }
    }

    private sealed class ChannelResolver : IScimChannelResolver
    {
        private readonly ScimProviderTestPolicy _policy;

        public ChannelResolver(
            ScimProviderTestPolicy policy
        )
        {
            _policy = policy;
        }

        public string? ResolveChannelId(
            ClaimsPrincipal caller
        ) => _policy.ChannelOf is { } channelOf
            ? channelOf(caller)
            : _policy.ConnectionOf(caller)
                .TenantId;
    }

    private sealed class ProvisioningResolver : IScimProvisioningAccessResolver
    {
        // A host option the policy leaves open keeps the provider's own default.
        private static readonly ScimProvisioningAccess s_defaults = new(
            new ScimProvisioningScope(ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId, "client"),
            ScimProviderTestPolicy.ServiceBase,
            _ => true,
            (_, _) => true,
            (_, _) => true);

        private readonly ScimProviderTestPolicy _policy;

        public ProvisioningResolver(
            ScimProviderTestPolicy policy
        )
        {
            _policy = policy;
        }

        public async ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            if (_policy.BeforeResolve is { } before)
            {
                await before(operation, cancellationToken);
            }

            if (!_policy.ProvisionedTypes.Contains(resourceType.Name)
                || _policy.DeniedOperations.Contains(operation))
            {
                return null;
            }

            var (tenantId, sourceId, clientId) = _policy.ConnectionOf(caller);

            return new ScimProvisioningAccess(
                new ScimProvisioningScope(
                    tenantId,
                    sourceId,
                    clientId,
                    putPolicy: _policy.PutPolicy?.Invoke(resourceType),
                    discloseObjectDenial: _policy.DiscloseObjectDenial),
                ScimProviderTestPolicy.ServiceBase,
                _policy.CanReadSchema,
                _policy.CanReadField,
                _policy.CanWriteField,
                _policy.SearchGrant)
            {
                PreferNoContentForPatch = _policy.PreferNoContentForPatch ?? s_defaults.PreferNoContentForPatch,
                RequireIfMatch = _policy.RequireIfMatch ?? s_defaults.RequireIfMatch,
                RepresentationLastModified = _policy.RepresentationLastModified,
                LogicalWrite = _policy.LogicalWrite,
                StrictWritePreconditions = _policy.StrictWritePreconditions,
                RejectUnknownMembers = _policy.RejectUnknownMembers,
            };
        }
    }
}
