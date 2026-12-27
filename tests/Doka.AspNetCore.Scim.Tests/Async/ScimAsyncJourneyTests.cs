using System.IO;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests : IAsyncLifetime
{
    private static readonly string[] s_deviceParts = ["first", "second"];
    private static readonly string[] s_bulkSchema = ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"];

    // WHY: These journeys change what the host answers while a request waits. The waits between the attempts have their
    // own cases on a clock those move, so here the worker looks again at its next scan.
    private static readonly TimeSpan s_promptRetry = TimeSpan.FromTicks(1);
    private readonly Authority _authority;

    private readonly string _db = Path.Combine(
        Path.GetTempPath(),
        Guid
            .NewGuid()
            .ToString("N")
        + ".db");

    private readonly ScimReplaceableKeyRing _keys = new();
    private readonly List<(WebApplication Host, HttpClient Client)> _retiredHosts = [];
    private readonly ECDsa _signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private DirectoryInfo? _mirrorKeyDirectory;
    private ServiceProvider? _mirrorKeys;
    private X509Certificate2? _transportCertificate;

    // WHY: The test listener speaks plain HTTP; the switch stands in for a TLS terminator that a test can remove.
    private bool _transportConfirmed = true;

    public ScimAsyncJourneyTests()
    {
        _authority = new Authority(new ECDsaSecurityKey(_signing));
    }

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

    public async ValueTask InitializeAsync() => await StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        foreach (var (host, client) in _retiredHosts)
        {
            client.Dispose();
            await host.StopAsync(TestContext.Current.CancellationToken);
            await host.DisposeAsync();
        }

        Client.Dispose();
        await App.StopAsync(TestContext.Current.CancellationToken);
        await App.DisposeAsync();
        _transportCertificate?.Dispose();
        _signing.Dispose();
        File.Delete(_db);
        if (_mirrorKeys is not null)
        {
            await _mirrorKeys.DisposeAsync();
            Assert
                .IsType<DirectoryInfo>(_mirrorKeyDirectory, exactMatch: false)
                .Delete(recursive: true);
        }
    }

    // WHY: The key of mirrored member carriers is wrapped with Data Protection, which refuses an ephemeral provider.
    private IDataProtectionProvider MirrorKeys()
    {
        _mirrorKeyDirectory ??= Directory.CreateTempSubdirectory("scim-async-mirror-");
        _mirrorKeys ??= new ServiceCollection()
            .AddDataProtection()
            .PersistKeysToFileSystem(_mirrorKeyDirectory)
            .Services
            .BuildServiceProvider();

        return _mirrorKeys.GetRequiredService<IDataProtectionProvider>();
    }

    private Task StartAsync(
        CancellationToken cancellationToken
    ) => StartAsync(new AsyncHostOptions(), cancellationToken);

    /// <summary>
    /// Starts a second host on the same store and returns the client of the first one, which keeps running until the
    /// test class is disposed.
    /// </summary>
    private async Task<HttpClient> StartSecondHostAsync(
        CancellationToken cancellationToken
    )
    {
        var firstClient = Client;
        _retiredHosts.Add((App, firstClient));
        await StartAsync(cancellationToken);

        return firstClient;
    }

    private async Task RestartAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(cancellationToken);
    }

    private async Task StartAsync(
        AsyncHostOptions settings,
        CancellationToken cancellationToken
    )
    {
        _authority.CycleDiscovery = settings.CycleCatalog;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Logging.ClearProviders();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        ConfigureAsyncServices(builder, settings);
        settings.Configure?.Invoke(builder);
        App = builder.Build();
        MapAsyncRoutes(App, settings);
        await using var scope = App.Services.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        await App.StartAsync(cancellationToken);
        Client = settings.ClientHandler is null
            ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan }
            : new HttpClient(settings.ClientHandler) { Timeout = Timeout.InfiniteTimeSpan };

        Client.BaseAddress = new Uri(App.Urls.Single() + "/scim/");
    }

    private void ConfigureAsyncServices(
        WebApplicationBuilder builder,
        AsyncHostOptions settings
    )
    {
        builder.Services.AddDbContext<Host>(options => options
            .UseSqlite("Data Source=" + _db + ";Pooling=False;Default Timeout=0", provider => provider.UseScim())
            .UseScimStore("Async_")
            .UseQueryTrackingBehavior(settings.Tracking));

        builder.Services.AddSingleton<IScimProxyTransportAuthority>(new ScimTestTransport(() => _transportConfirmed));
        builder.Services.AddScimResourceStore<Host>();
        if (settings.Ids is not null)
        {
            builder.Services.AddScoped(_ => settings.Ids());
        }

        if (_authority.QualifyDuplicates)
        {
            AddDuplicateAgreements(builder.Services);
        }

        if (_authority.QualifyMembers)
        {
            AddMemberAgreement(builder.Services);
        }

        if (settings.MaximumJsonDepth is { } depth)
        {
            builder.Services.AddSingleton(new ScimRequestBodyOptions { MaximumJsonDepth = depth });
        }

        builder.Services.AddScimTestChallenge();
        builder.Services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        builder.Services.AddSingleton<IScimDeviceCredentialDisclosure>(_authority);
        builder.Services.AddSingleton<IScimEndpointEnrollmentAuthority>(_authority);
        builder.Services.AddSingleton<IScimEndpointAuthenticationPolicy, ScimEndpointEnrollmentPolicy>();
        builder.Services.AddSingleton(
            _authority.MirrorMembers
                ? MirrorKeys()
                : _keys);

        builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(_authority);
        builder.Services.AddSingleton<IScimAsyncAuthority>(_authority);
        builder.Services.AddSingleton<IScimMeResolver>(_authority);
        builder.Services.AddSingleton<IScimProvisioningAccessResolver>(_authority);
        builder.Services.AddScimTestProfileChannels(
            [
                ScimResourceCatalog.Standard,
                s_membershipCatalog,
                .. settings.CycleCatalog is { } cycle
                    ? [cycle]
                    : Array.Empty<ScimResourceCatalog>(),
                .. settings.MountedUser is { } user
                    ? [new ScimResourceCatalog([user])]
                    : Array.Empty<ScimResourceCatalog>(),
            ],
            caller => caller.Identity?.Name is "other-tenant" or "mode-none"
                ? "second"
                : "tenant",
            _ => _authority.Profile,
            "tenant",
            "second");

        builder.Services.AddScimChannels(
            ScimResourceCatalog.Standard,
            channels => channels
                .AddFeed("group-notices", "tenant")
                .AddFeed("full", "tenant")
                .AddFeed("notice", "tenant"));

        builder.Services.AddSingleton<IScimSetFeedAuthority>(_authority);
        builder.Services.AddSingleton(new ScimBulkOptions { IncludeSuccessResponses = settings.IncludeSuccess });
        if (settings.Clock is not null)
        {
            builder.Services.AddSingleton(settings.Clock);
        }

        builder.Services.AddSingleton(
            new ScimAsyncOptions
            {
                Enabled = settings.AsyncEnabled,
                Mode = settings.HostMode,
                WorkerInterval = TimeSpan.FromMilliseconds(50),
                RetryDelay = s_promptRetry,
                MaximumRetryDelay = s_promptRetry,
                IncludeSuccessBody = settings.IncludeSuccess,
                ConcealRemoved = settings.ConcealRemoved,
            });

        builder.Services.AddScimProvider();
    }

    private void AddDuplicateAgreements(
        IServiceCollection services
    )
    {
        services.AddSingleton<IScimClientAgreementAuthority>(_authority);
        AddDuplicateRule(services, "POST", "/Users", "/userName", ScimDuplicateChoice.Last);
        AddDuplicateRule(services, "PATCH", "/Users/{id}", "/Operations/*/value", ScimDuplicateChoice.First);
        AddDuplicateRule(services, "POST", "/Users/.search", "/count", ScimDuplicateChoice.Last);
        AddDuplicateRule(services, "POST", "/Bulk", "/Operations/*/data/POST/Users/userName", ScimDuplicateChoice.Last);
        services.AddScoped<IScimResourceMapping<Host>, DuplicateMapping<Host>>();
        services.AddScimSharedTransactionMapping<Host, SharedProjection, DuplicateMapping<SharedProjection>>((_,
            connection,
            options) => options.UseSqlite(connection, provider => provider.UseScim()));

        services.AddScoped<IScimResourceMapping<Host>>(_ => new ScimDeliveryMapping<Host>(
            new ScimDeliveryProfile(
                "tenant",
                "source",
                "downstream",
                "identity",
                1,
                ScimIdentityResourceTypes.User,
                [new ScimFilterPath(null, "userName", null), new ScimFilterPath(null, "displayName", null)])));
    }

    private void AddDuplicateRule(
        IServiceCollection services,
        string method,
        string endpoint,
        string path,
        ScimDuplicateChoice choice
    ) => services.AddScoped(_ => new ScimDuplicateAgreement(
        "tenant",
        "source",
        "original",
        method,
        endpoint,
        _authority.DuplicateVersion,
        new Dictionary<string, ScimDuplicateChoice> { [path] = choice }));

    private static void MapAsyncRoutes(
        WebApplication app,
        AsyncHostOptions settings
    )
    {
        app.Use(async (http, next) =>
        {
            http.User = Authority.Principal(
                http
                    .Request
                    .Headers["X-Actor"]
                    .ToString());

            await next();
        });

        app
            .MapGroup("/membership-worker")
            .MapScimProvider(s_membershipCatalog.ResourceTypes);

        if (settings.CycleCatalog is not null)
        {
            app
                .MapGroup("/mixed")
                .MapScimProvider(settings.CycleCatalog.ResourceTypes);
        }

        var routes = app.MapGroup("/scim");
        routes.MapScimDiscovery();
        if (settings.MountedUser is null)
        {
            routes.MapScimIdentities();
        }
        else
        {
            routes.MapScimIdentities(resourceTypes: [settings.MountedUser]);
        }

        routes.MapScimBulk();
        routes.MapScimAsyncResults();
        routes.MapScimSetDelivery();
    }

    private static async Task<JsonElement> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    ) => JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(cancellationToken));

    private Task<string> ResultAsync(
        string target,
        CancellationToken cancellationToken
    ) => ResultAsync(target, "original", cancellationToken);

    private async Task<string> ResultAsync(
        string target,
        string actor,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            using var response = await SendAsync(
                HttpMethod.Get,
                target,
                new AsyncSend { Actor = actor },
                cancellationToken);

            if (response.StatusCode != HttpStatusCode.Accepted)
            {
                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (response.StatusCode != HttpStatusCode.OK
                    || mediaType != "application/secevent+jwt")
                {
                    throw new InvalidOperationException(
                        FormattableString.Invariant(
                            $"Expected a signed completion, got {(int)response.StatusCode} {mediaType}."));
                }

                return await response.Content.ReadAsStringAsync(cancellationToken);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(30), cancellationToken);
        }
    }

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string target,
        CancellationToken cancellationToken
    ) => SendAsync(method, target, new AsyncSend(), cancellationToken);

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string target,
        string body,
        CancellationToken cancellationToken
    ) => SendAsync(method, target, new AsyncSend(body), cancellationToken);

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string target,
        AsyncSend send,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
        request.Headers.Add("X-Actor", send.Actor);
        if (send.Async)
        {
            request.Headers.Add("Prefer", "respond-async");
        }

        if (send.Wait.HasValue)
        {
            request.Headers.Add("Prefer", FormattableString.Invariant($"wait={send.Wait}"));
        }

        if (send.Condition is not null)
        {
            request.Headers.Add("If-Match", send.Condition);
        }

        if (send.NoneMatch is not null)
        {
            request.Headers.Add("If-None-Match", send.NoneMatch);
        }

        if (send.Body is not null)
        {
            request.Content = new StringContent(send.Body, Encoding.UTF8, "application/scim+json");
        }

        return await (send.Client ?? Client).SendAsync(request, cancellationToken);
    }

    /// <summary>Throws when an arranged step did not end with the expected outcome.</summary>
    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "The arranged step ended with " + actual + " instead of " + expected + ".");
        }
    }

    /// <summary>
    /// Optional request settings of a journey call; the defaults send a plain request as the original caller.
    /// </summary>
    private sealed record AsyncSend(string? Body = null)
    {
        public bool Async { get; init; }
        public string Actor { get; init; } = "original";
        public string? Condition { get; init; }
        public int? Wait { get; init; }
        public string? NoneMatch { get; init; }
        public HttpClient? Client { get; init; }
    }

    /// <summary>Optional host settings of a journey start; the defaults start the ordinary request-mode host.</summary>
    private sealed record AsyncHostOptions
    {
        public bool IncludeSuccess { get; init; } = true;
        public bool ConcealRemoved { get; init; }
        public int? MaximumJsonDepth { get; init; }
        public ScimAsyncMode HostMode { get; init; } = ScimAsyncMode.Request;
        public bool AsyncEnabled { get; init; } = true;
        public TimeProvider? Clock { get; init; }
        public Func<ScimResourceIdAllocator>? Ids { get; init; }
        public Action<WebApplicationBuilder>? Configure { get; init; }
        public HttpMessageHandler? ClientHandler { get; init; }
        public QueryTrackingBehavior Tracking { get; init; } = QueryTrackingBehavior.TrackAll;
        public ScimResourceTypeDefinition? MountedUser { get; init; }
        public ScimResourceCatalog? CycleCatalog { get; init; }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }

        public DbSet<DuplicateEffect> DuplicateEffects => Set<DuplicateEffect>();
    }

    private sealed class SharedProjection : DbContext
    {
        public SharedProjection(
            DbContextOptions<SharedProjection> options
        ) : base(options) { }

        // WHY: EF Core discovers the entity type through this property; no test reads the set itself.
        [UsedImplicitly]
        public DbSet<DuplicateEffect> DuplicateEffects => Set<DuplicateEffect>();
    }

    private sealed class DuplicateEffect
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string? Display { get; init; }
        public string Context { get; init; } = "";
    }

    private sealed class DuplicateMapping<TContext> : IScimResourceMapping<TContext>
        where TContext : DbContext
    {
        public Task StageAsync(
            TContext context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            if (change.After is not null
                && change.Type.Name == "User")
            {
                context
                    .Set<DuplicateEffect>()
                    .Add(
                        new DuplicateEffect
                        {
                            Name = Assert.IsType<string>(
                                change
                                    .After
                                    .Resource
                                    .GetProperty("userName")
                                    .GetString(),
                                exactMatch: false),
                            Display = change.After.Resource.TryGetProperty("displayName", out var name)
                                ? name.GetString()
                                : null,
                            Context = typeof(TContext).Name,
                        });
            }

            return Task.CompletedTask;
        }
    }

    private sealed class Authority : IScimAsyncAuthority, IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver,
        IScimSetFeedAuthority, IScimDeviceCredentialDisclosure, IScimEndpointEnrollmentAuthority,
        IScimClientAgreementAuthority, IScimMeResolver
    {
        internal const string Issuer = "https://issuer.example/scim";
        internal const string Audience = "https://client.example/set";
        internal Action? AfterAliasResolution;
        internal volatile bool AgreedRetrieval;
        internal volatile string? AliasKey;
        internal volatile bool AliasRedirect;
        internal volatile string? AliasSubject;
        internal Action<string?>? BeforeHistoricalGrant;
        internal Func<string?, bool>? CanReadHistoricalSubject;
        internal volatile bool CanRun;
        internal volatile string? DeniedManagerDisplayId;
        internal volatile string? DeniedPatchReadField;
        internal volatile string? DeniedWriteField;
        internal volatile bool DenyPatchMemberReferenceRead;
        internal volatile string DisclosureRevision = "initial";
        internal volatile string DuplicateVersion = "r1";
        internal volatile bool MemberInEmails;
        internal volatile string? MemberReceiver;
        internal volatile string MemberVersion = "m1";
        internal volatile bool MirrorMembers;
        internal volatile bool PermanentDenial;
        internal volatile ScimPutPolicy? PutPolicy;
        internal volatile bool RevokeCycleDisplay;
        internal volatile ScimResourceCatalog? SiteTargets;
        internal volatile bool StopNewAsync;
        internal volatile bool StrictWritePreconditions;
        internal volatile ScimResourceTypeDefinition? UserAsyncBinding;

        public Authority(
            SecurityKey key
        )
        {
            Key = key;
        }

        internal ScimCompatibilityProfile Profile { get; set; }

        internal SecurityKey Key { get; }
        internal ScimSetEventPolicy? SubjectPolicy { get; set; }
        internal ScimResourceCatalog? CycleDiscovery { get; set; }
        internal Func<ScimProvisioningScope, ScimProvisioningScope>? CompletionGrantScope { get; set; }
        internal Func<ScimProvisioningScope, ScimProvisioningScope>? CompletionFeedScope { get; set; }
        internal bool OmitCompletionFeed { get; set; }
        internal ScimCompletionCredentials? CompletionCredentials { get; set; }
        internal ScimSetEncryption? CompletionEncryption { get; set; }
        internal string? CompletionFeedRevision { get; set; }
        internal bool CanReadDirectory { get; set; } = true;
        internal Func<Task>? WaitForRegistrations { get; set; }
        internal bool RequireSingleIfMatch { get; set; }
        internal bool QualifyDuplicates { get; set; }
        internal bool QualifyMembers { get; set; }
        internal bool RejectUnknownMembers { get; set; }
        internal ConcurrentQueue<string> AuthorizedAnchors { get; } = new();
        internal bool RequireSubjectName { get; set; }
        internal bool Dual { get; set; }
        internal bool Prearranged { get; set; }
        internal ConcurrentQueue<string> DuplicateUses { get; } = new();
        internal ConcurrentQueue<string> MemberUses { get; } = new();
        internal ScimSetPeer? ImportPushPeer { get; set; }
        internal Func<ScimServiceCapabilities>? OriginalCapabilities { get; set; }

        internal Func<ScimProvisioningScope, CancellationToken, Task<ClaimsPrincipal?>>? Restore { get; set; }

        internal ScimLogicalWriteIdentity? LogicalWrite { get; set; }

        internal Func<ScimProvisioningScope, ScimProvisioningOperation, ScimProvisioningScope>? GroupProvisioningScope
        {
            get;
            set;
        }

        internal bool HideEndpointTokenOnRead { get; set; }

        public Task<ScimAsyncGrant?> ConfirmExecutionDenialAsync(
            ScimProvisioningScope owner,
            string resourceType,
            string method,
            string subjectId,
            string transactionId,
            CancellationToken cancellationToken
        ) => PermanentDenial
            ? ResolveAsync(Principal(owner.ActorId), resourceType, method, subjectId, true, cancellationToken)
            : Task.FromResult<ScimAsyncGrant?>(null);

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimProvisioningScope?>(
            new ScimProvisioningScope(
                Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
                    .Name is "other-tenant" or "mode-none"
                    ? "second"
                    : "tenant",
                caller.Identity.Name is "other-source" or "mode-request"
                    ? "second"
                    : "source",
                Assert.IsType<string>(caller.Identity.Name, exactMatch: false),
                putPolicy: PutPolicy));

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        ) => Restore?.Invoke(original, cancellationToken)
            ?? Task.FromResult(
                CanRun
                    ? Principal(original.ActorId)
                    : null);

        public async Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        )
        {
            if (historicalResult)
            {
                Interlocked
                    .Exchange(ref BeforeHistoricalGrant, null)
                    ?.Invoke(resourceId);

                if (CanReadHistoricalSubject?.Invoke(resourceId) == false)
                {
                    return null;
                }
            }

            var scope = Assert.IsType<ScimProvisioningScope>(
                await IdentifyAsync(caller, cancellationToken),
                exactMatch: false);

            if (resourceType == "Site")
            {
                return new ScimAsyncGrant(
                    scope.WithReferenceCatalog(SiteTargets ?? s_membershipCatalog),
                    s_workerSite,
                    DisclosureRevision,
                    Issuer,
                    Audience,
                    new SigningCredentials(Key, SecurityAlgorithms.EcdsaSha256),
                    CompletionFeed: new ScimSetFeed(
                        scope,
                        "completions",
                        DisclosureRevision,
                        Issuer,
                        Audience,
                        scope.ActorId)) { SubjectPolicy = SubjectPolicy };
            }

            var resultScope = CompletionGrantScope?.Invoke(scope) ?? scope;
            var feedScope = CompletionFeedScope?.Invoke(scope) ?? scope;

            return new ScimAsyncGrant(
                resultScope,
                resourceType switch
                {
                    "Group" => ScimIdentityResourceTypes.Group,
                    "EndpointApp" => ScimDeviceResourceTypes.EndpointApp,
                    "Device" => ScimDeviceResourceTypes.Device,
                    _ => UserAsyncBinding ?? ScimIdentityResourceTypes.User,
                },
                DisclosureRevision,
                Issuer,
                Audience,
                new SigningCredentials(Key, SecurityAlgorithms.EcdsaSha256),
                Encryption: CompletionEncryption,
                CompletionFeed: OmitCompletionFeed
                    ? null
                    : new ScimSetFeed(feedScope, "completions", DisclosureRevision, Issuer, Audience, scope.ActorId)
                    {
                        DisclosureRevision = CompletionFeedRevision,
                    })
            {
                SubjectPolicy = SubjectPolicy,
                Credentials = CompletionCredentials,
            };
        }

        public Task<bool> CanNavigateDirectoryAsync(
            ClaimsPrincipal caller,
            ScimProvisioningScope owner,
            string directory,
            CancellationToken cancellationToken
        ) => Task.FromResult(CanReadDirectory);

        public string? IdentifyClient(
            ClaimsPrincipal caller,
            string tenantId,
            string sourceId
        ) => caller.Identity?.Name is "other-tenant" or "other-source"
            ? "original"
            : caller.Identity?.Name;

        public void RecordUse(
            ScimDuplicateAgreement agreement,
            int removedMembers
        ) => DuplicateUses.Enqueue(
            agreement.Version
            + " "
            + agreement.Method
            + " "
            + agreement.Endpoint
            + " "
            + removedMembers.ToString(CultureInfo.InvariantCulture));

        public void RecordUse(
            ScimMemberAgreement agreement,
            int mappedMembers
        ) => MemberUses.Enqueue(
            agreement.Version
            + " "
            + agreement.ResourceType.Name
            + " "
            + mappedMembers.ToString(CultureInfo.InvariantCulture));

        public string GetRevision(
            ScimProvisioningScope scope
        ) => "fixture-policy-v1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => scope.ActorId == "original";

        public bool HasAgreedTokenRetrieval(
            ScimProvisioningScope scope,
            string resourceId
        ) => AgreedRetrieval && scope.ActorId == "original";

        public async ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            var scope = Assert.IsType<ScimProvisioningScope>(
                await IdentifyAsync(caller, cancellationToken),
                exactMatch: false);

            var mode = caller.Identity?.Name switch
            {
                "mode-long" => StopNewAsync
                    ? "NoNe"
                    : "LoNg",
                "mode-request" => "ReQuEsT",
                "mode-none" or "synchronous" => "NoNe",
                "password-disabled" => "request",
                _ => null,
            };

            var inherits = caller.Identity?.Name is "inherited" or "hidden-mode";

            return new ScimDiscoveryAccess(
                scope.TenantId,
                scope.SourceId,
                new Uri(Issuer),
                _ => true,
                (_, path) => caller.Identity?.Name != "hidden-mode" || path != "securityEvents.asyncRequest",
                resourceTypes: CycleDiscovery?.ResourceTypes
                ??
                [
                    ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group,
                    ScimDeviceResourceTypes.EndpointApp, ScimDeviceResourceTypes.Device, s_workerSite,
                ],
                capabilities: mode is null && !inherits
                    ? caller.Identity?.Name == "original"
                        ? OriginalCapabilities?.Invoke()
                        : null
                    : new ScimServiceCapabilities(
                        [new ScimAuthenticationScheme("test", "Test", "Test authentication.")],
                        changePassword: false,
                        bulkMaxOperations: 10,
                        bulkMaxPayloadSize: 16384,
                        asyncRequest: mode));
        }

        public ScimEndpointEnrollment? Resolve(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            string? subjectName
        ) => subjectName is null && RequireSubjectName
            ? null
            : new ScimEndpointEnrollment(
                scope.TenantId,
                scope.SourceId,
                resourceId,
                applicationType,
                "service",
                "p1",
                AuthorizedAnchors.ToArray(),
                true,
                Dual,
                Prearranged);

        public async ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        )
        {
            if (WaitForRegistrations is not null
                && operation == ScimProvisioningOperation.Create)
            {
                await WaitForRegistrations();
            }

            var scope = Assert.IsType<ScimProvisioningScope>(
                await IdentifyAsync(caller, cancellationToken),
                exactMatch: false);

            var binding = new ScimMeBinding(
                scope.TenantId,
                scope.SourceId,
                ScimIdentityResourceTypes.User,
                AliasSubject,
                AliasRedirect) { SubjectKey = AliasKey };

            Interlocked
                .Exchange(ref AfterAliasResolution, null)
                ?.Invoke();

            return binding;
        }

        public async ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
                .Name
            == "denied-create"
            && operation == ScimProvisioningOperation.Create
                ? null
                : new ScimProvisioningAccess(
                    await ProvisioningScopeAsync(caller, resourceType, operation, cancellationToken),
                    new Uri(Issuer),
                    _ => true,
                    (_, path) => (resourceType != s_workerSite || path != "meta")
                        && !(operation == ScimProvisioningOperation.Read
                            && resourceId is not null
                            && resourceId == DeniedManagerDisplayId
                            && path == "displayName")
                        && !(DenyPatchMemberReferenceRead
                            && operation == ScimProvisioningOperation.Patch
                            && path == "members.$ref")
                        && !(operation == ScimProvisioningOperation.Patch && path == DeniedPatchReadField),
                    (_, path) => (!RevokeCycleDisplay || path != "displayName") && path != DeniedWriteField,
                    new ScimSearchGrant(null, "fixture"))
                {
                    RequireIfMatch = RequireSingleIfMatch,
                    LogicalWrite = LogicalWrite,
                    StrictWritePreconditions = StrictWritePreconditions,
                    PreferNoContentForPatch = caller.Identity.Name == "minimal-patch",
                    RejectUnknownMembers = RejectUnknownMembers,
                };

        public async Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        )
        {
            var scope = Assert.IsType<ScimProvisioningScope>(
                await IdentifyAsync(caller, cancellationToken),
                exactMatch: false);

            return new ScimSetFeedGrant(
                new ScimSetFeed(scope, feedId, DisclosureRevision, Issuer, Audience, scope.ActorId)
                {
                    DisclosureRevision = feedId == "completions"
                        ? CompletionFeedRevision
                        : null,
                },
                Key,
                Peer: operation == ScimSetFeedOperation.Transmit && ImportPushPeer is { } peer
                    ? peer with { Endpoint = new Uri(peer.Endpoint, feedId) }
                    : null);
        }

        internal static ClaimsPrincipal Principal(
            string name
        ) => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], "test"));

        private async ValueTask<ScimProvisioningScope> ProvisioningScopeAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        )
        {
            var scope = Assert.IsType<ScimProvisioningScope>(
                await IdentifyAsync(caller, cancellationToken),
                exactMatch: false);

            if (type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id
                && operation == ScimProvisioningOperation.Read
                && HideEndpointTokenOnRead)
            {
                return scope.WithEnrollmentResponse(path => path != "clientToken");
            }

            return type == ScimIdentityResourceTypes.Group && GroupProvisioningScope is { } group
                ? group(scope, operation)
                : scope;
        }
    }
}
