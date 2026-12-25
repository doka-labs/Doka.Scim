using System.Threading.Channels;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed class ScimSetMethodTests
{
    private const string ErrorSchema = "urn:ietf:params:scim:api:messages:2.0:Error";

    public static MatrixTheoryData<bool, string, string> WrongMethods() => new(
        [true, false],
        ["GET", "PUT", "PATCH", "DELETE"],
        ["Push", "Poll"]);

    public static MatrixTheoryData<bool, string> Routes() => new([true, false], ["Push", "Poll"]);

    public static MatrixTheoryData<bool, string, string> AllMethods() => new(
        [true, false],
        ["POST", "GET", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"],
        ["Push", "Poll"]);

    public static MatrixTheoryData<string, string> AllMethodsOnDedicatedRoutes() => new(
        ["POST", "GET", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"],
        ["Push", "Poll"]);

    [Theory]
    [MemberData(nameof(WrongMethods))]
    public async Task Send_WrongMethodOnEventRoute_Returns405WithAllowAndScimError(
        bool belowProvider,
        string method,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(new HttpMethod(method), "account", route);

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(["POST", "OPTIONS"], response.Content.Headers.Allow);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        var status = error.GetProperty("status");
        Assert.Equal(JsonValueKind.String, status.ValueKind);
        Assert.Equal("405", status.GetString());
        Assert.False(error.TryGetProperty("scimType", out _));
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Send_WrongMethodOnEventRoute_AuditsTheTenantAndSourceOfTheFeed(
        bool belowProvider,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var audit = new CaptureAudit();
        await using var host = await SetHost.StartAsync(belowProvider, true, audit, cancellationToken);
        using var request = host.Request(HttpMethod.Get, "account", route);

        // Act
        using var response = await host.SendAsync(request, cancellationToken);
        var observation = await audit.Observations.Reader.ReadAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal("tenant", observation.Tenant);
        Assert.Equal("source", observation.Source);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Head_EventRoute_Returns405WithAllow(
        bool belowProvider,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(HttpMethod.Head, "account", route);

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(["POST", "OPTIONS"], response.Content.Headers.Allow);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Options_EventRoute_Returns204WithAllow(
        bool belowProvider,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(HttpMethod.Options, "account", route);

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["POST", "OPTIONS"], response.Content.Headers.Allow);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Send_UnknownMethodOnEventRoute_Returns501WithScimError(
        bool belowProvider,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(new HttpMethod("FOO"), "account", route);

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "501",
            error
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task SendRequest_MethodNotInUppercaseOnTheWire_Returns501Error(
        bool belowProvider,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);

        // Act
        var (status, body) = await host.SendRawAsync("post", "account", route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, status);
        Assert.Equal(
            "501",
            body
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Post_BrokenBodyWithoutCredentials_Returns401BeforeTheBodyIsRead(
        bool belowProvider,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(HttpMethod.Post, "account", route);
        request.Headers.Authorization = null;
        request.Content = new StringContent("not-a-token", Encoding.UTF8, "application/secevent+jwt");

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(AllMethods))]
    public async Task Send_AnyMethodWithoutCredentials_Returns401BeforeTheMethodIsJudged(
        bool belowProvider,
        string method,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(new HttpMethod(method), "account", route);
        request.Headers.Authorization = null;

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "Bearer",
            Assert.Single(response.Headers.WwwAuthenticate)
                .Scheme);

        Assert.Empty(response.Content.Headers.Allow);
        Assert.True(response.Headers.CacheControl?.NoStore);
        await AssertErrorAsync(response, method, "Authentication required.", cancellationToken);
    }

    [Theory]
    [MemberData(nameof(AllMethods))]
    public async Task Send_AnyMethodOverUnqualifiedTransport_Returns404BeforeTheMethodIsJudged(
        bool belowProvider,
        string method,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(new HttpMethod(method), "account", route);
        request.Headers.Add(HeaderTransportAuthority.Header, "unqualified");

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
        Assert.True(response.Headers.CacheControl?.NoStore);
        await AssertErrorAsync(response, method, "The event feed is not available.", cancellationToken);
    }

    [Theory]
    [MemberData(nameof(AllMethods))]
    public async Task Send_AnyMethodOnUnavailableFeed_Returns404BeforeTheMethodIsJudged(
        bool belowProvider,
        string method,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(new HttpMethod(method), FeedAuthority.UnavailableFeed, route);

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
        Assert.True(response.Headers.CacheControl?.NoStore);
        await AssertErrorAsync(response, method, "The event feed is not available.", cancellationToken);
    }

    [Theory]
    [MemberData(nameof(AllMethodsOnDedicatedRoutes))]
    public async Task Send_AnyMethodWithoutFeedService_Returns404BeforeTheMethodIsJudged(
        string method,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(false, false, cancellationToken);
        using var request = host.Request(new HttpMethod(method), "account", route);

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
        Assert.True(response.Headers.CacheControl?.NoStore);
        await AssertErrorAsync(response, method, "The event feed is not available.", cancellationToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_PollWithImmediateReturn_Returns200WithSets(
        bool belowProvider
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(HttpMethod.Post, "account", "Poll");
        request.Content = new StringContent("{\"returnImmediately\":true}", Encoding.UTF8, "application/json");

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var result = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            JsonValueKind.Object,
            result.GetProperty("sets")
                .ValueKind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_PushWithSignedSet_Returns202(
        bool belowProvider
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(HttpMethod.Post, "account", "Push");
        request.Content = new StringContent(host.SignSet(), Encoding.ASCII, "application/secevent+jwt");

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Post_EventRouteWithOtherMediaType_Returns415WithAccept(
        bool belowProvider,
        string route
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(belowProvider, true, cancellationToken);
        using var request = host.Request(HttpMethod.Post, "account", route);
        request.Content = new StringContent("{}", Encoding.UTF8, "application/scim+json");
        var accepted = route == "Push"
            ? "application/secevent+jwt"
            : "application/json";

        // Act
        using var response = await host.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal([accepted], response.Headers.GetValues("Accept"));
        Assert.Empty(response.Content.Headers.Allow);
        await AssertErrorAsync(
            response,
            "POST",
            $"This endpoint accepts the media type {accepted}.",
            cancellationToken);
    }

    /// <summary>Asserts the SCIM error of a refused request, or no content for HEAD.</summary>
    private static async Task AssertErrorAsync(
        HttpResponseMessage response,
        string method,
        string detail,
        CancellationToken cancellationToken
    )
    {
        if (method == "HEAD")
        {
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));

            return;
        }

        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            detail,
            error
                .GetProperty("detail")
                .GetString());
    }

    private static async Task<JsonElement> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.Clone();
    }

    /// <summary>Maps the event routes below the complete provider or as dedicated routes of the host.</summary>
    private sealed class SetHost : IAsyncDisposable
    {
        private const string ProviderBase = "/scim/v2";
        private readonly WebApplication _app;
        private readonly string _basePath;
        private readonly HttpClient _client;
        private readonly ScimSqliteFile _database;
        private readonly ECDsa _signer;

        private SetHost(
            WebApplication app,
            ScimSqliteFile database,
            ECDsa signer,
            string basePath
        )
        {
            _app = app;
            _database = database;
            _signer = signer;
            _basePath = basePath;
            _client = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(app.Urls.Single()),
            };
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAndDisposeAsync();
            await _database.DisposeAsync();
            _signer.Dispose();
        }

        internal static Task<SetHost> StartAsync(
            bool belowProvider,
            bool registerDelivery,
            CancellationToken cancellationToken
        ) => StartAsync(belowProvider, registerDelivery, null, cancellationToken);

        internal static async Task<SetHost> StartAsync(
            bool belowProvider,
            bool registerDelivery,
            IScimAccessAudit? audit,
            CancellationToken cancellationToken
        )
        {
            var database = await ScimSqliteFile.CreateAsync(cancellationToken);
            var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Logging.ClearProviders();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder
                .Services
                .AddAuthentication("test")
                .AddScheme<AuthenticationSchemeOptions, BearerNameAuthentication>("test", _ => { });

            builder.Services.AddSingleton<IScimProxyTransportAuthority, HeaderTransportAuthority>();
            builder.Services.AddSingleton<IScimDiscoveryAccessResolver, DiscoveryResolver>();
            builder.Services.AddSingleton<IScimProvisioningAccessResolver, ProvisioningResolver>();
            builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
            builder.Services.AddSingleton<IDataProtectionProvider>(new ScimReplaceableKeyRing());
            builder.Services.AddDbContext<HostContext>(options => options
                .UseSqlite(database.ConnectionString, provider => provider.UseScim())
                .UseScimStore("Host_"));

            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<HostContext>();

            builder.Services.AddScimProvider();
            if (audit is not null)
            {
                builder.Services.AddSingleton(audit);
            }

            if (registerDelivery)
            {
                builder.Services.AddSingleton<IScimSetFeedAuthority>(new FeedAuthority(new ECDsaSecurityKey(signer)));
            }

            var app = builder.Build();
            app.UseAuthentication();
            if (belowProvider)
            {
                app
                    .MapGroup(ProviderBase)
                    .MapScimProvider();
            }
            else
            {
                app.MapScimSetDelivery();
            }

            await using (var scope = app.Services.CreateAsyncScope())
            {
                await scope
                    .ServiceProvider
                    .GetRequiredService<HostContext>()
                    .Database
                    .EnsureCreatedAsync(cancellationToken);
            }

            await app.StartAsync(cancellationToken);

            return new SetHost(
                app,
                database,
                signer,
                belowProvider
                    ? ProviderBase
                    : string.Empty);
        }

        /// <summary>Builds a request of an authenticated caller over qualified transport.</summary>
        internal HttpRequestMessage Request(
            HttpMethod method,
            string feedId,
            string route
        )
        {
            var request = new HttpRequestMessage(
                method,
                new Uri($"{_basePath}/Events/{feedId}/{route}", UriKind.Relative));

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");

            return request;
        }

        /// <summary>Sends a request without a body whose method token reaches the route exactly as given.</summary>
        internal Task<(HttpStatusCode Status, JsonElement Body)> SendRawAsync(
            string method,
            string feedId,
            string route,
            CancellationToken cancellationToken
        ) => ScimRawExchange.SendAsync(
            new Uri(_app.Urls.Single()),
            method,
            $"{_basePath}/Events/{feedId}/{route}",
            "client",
            cancellationToken);

        internal string SignSet() => ScimSetCodec.Sign(
            FeedAuthority.Issuer,
            FeedAuthority.Audience,
            "transaction-1",
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            new DateTimeOffset(
                2026,
                1,
                2,
                3,
                4,
                5,
                TimeSpan.Zero),
            new SigningCredentials(new ECDsaSecurityKey(_signer), SecurityAlgorithms.EcdsaSha256));

        internal Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => _client.SendAsync(request, cancellationToken);
    }

    private sealed class CaptureAudit : IScimAccessAudit
    {
        internal Channel<ScimAccessObservation> Observations { get; } =
            Channel.CreateUnbounded<ScimAccessObservation>();

        public Task RecordAsync(
            ScimAccessObservation observation,
            CancellationToken cancellationToken
        ) => Observations
            .Writer
            .WriteAsync(observation, cancellationToken)
            .AsTask();
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }
    }

    private sealed class HeaderTransportAuthority : IScimProxyTransportAuthority
    {
        internal const string Header = "X-Test-Transport";

        public Task<bool> AcceptAsync(
            HttpContext context,
            CancellationToken cancellationToken
        ) => Task.FromResult(!context.Request.Headers.ContainsKey(Header));
    }

    private sealed class FeedAuthority : IScimSetFeedAuthority
    {
        internal const string UnavailableFeed = "unavailable";
        internal const string Issuer = "issuer";
        internal const string Audience = "audience";
        private readonly ECDsaSecurityKey _key;

        internal FeedAuthority(
            ECDsaSecurityKey key
        )
        {
            _key = key;
        }

        public Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            feedId == UnavailableFeed
                ? null
                : new ScimSetFeedGrant(
                    new ScimSetFeed(
                        new ScimProvisioningScope("tenant", "source", "actor"),
                        feedId,
                        "version1",
                        Issuer,
                        Audience,
                        "receiver"),
                    _key));
    }

    private sealed class DiscoveryResolver : IScimDiscoveryAccessResolver
    {
        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "tenant",
                "source",
                new Uri("https://scim.example/scim/v2"),
                _ => true,
                (_, _) => true));
    }

    private sealed class ProvisioningResolver : IScimProvisioningAccessResolver
    {
        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(null);
    }

    private sealed class BearerNameAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public BearerNameAuthentication(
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
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, header[7..]), .. ScimTestTokens.Valid()],
                Scheme.Name);

            return Task.FromResult(
                AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
