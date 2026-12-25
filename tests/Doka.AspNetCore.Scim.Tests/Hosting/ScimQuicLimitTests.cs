using System.Net.Quic;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimQuicLimitTests
{
    private const string AcceptedTarget = "/v2/Schemas?q=%2F";
    private const string RejectedTarget = "/v2/Schemas?q=%2F%2F";

    [Fact]
    public async Task GetSchemas_Http3TargetWithinTheLimit_ReturnsTheAuthorizedSchema()
    {
        // Arrange
        SkipWithoutQuic();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await QuicHost.StartAsync(cancellationToken);

        // Act
        using var accepted = await host.Client.GetAsync(AcceptedTarget, cancellationToken);
        var representation = await accepted.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpVersion.Version30, accepted.Version);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal("application/json", accepted.Content.Headers.ContentType?.ToString());
        using var schemaList = JsonDocument.Parse(representation);
        var schema = Assert.Single(
            schemaList
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            ScimIdentitySchemas.User.Id,
            schema
                .GetProperty("id")
                .GetString());

        var names = schema
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(field => field
                .GetProperty("name")
                .GetString())
            .ToArray();

        Assert.Contains("userName", names);
        Assert.DoesNotContain("displayName", names);
        Assert.Equal(1, host.Catalog.Calls);
    }

    [Fact]
    public async Task HeadSchemas_Http3TargetWithinTheLimit_ReturnsTheHeadersOfGetWithoutBody()
    {
        // Arrange
        SkipWithoutQuic();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await QuicHost.StartAsync(cancellationToken);
        using var accepted = await host.Client.GetAsync(AcceptedTarget, cancellationToken);
        var representation = await accepted.Content.ReadAsByteArrayAsync(cancellationToken);
        using var request = CreateHead(AcceptedTarget);

        // Act
        using var headers = await host.Client.SendAsync(request, cancellationToken);
        var content = await headers.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpVersion.Version30, headers.Version);
        Assert.Equal(HttpStatusCode.OK, headers.StatusCode);
        Assert.Equal(representation.LongLength, headers.Content.Headers.ContentLength);
        Assert.Equal(accepted.Content.Headers.ContentType, headers.Content.Headers.ContentType);
        Assert.Empty(content);
        Assert.Equal(2, host.Catalog.Calls);
    }

    [Fact]
    public async Task GetSchemas_Http3TargetAboveTheLimit_Returns414ErrorBeforeTheResolver()
    {
        // Arrange
        SkipWithoutQuic();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await QuicHost.StartAsync(cancellationToken);

        // Act
        using var rejected = await host.Client.GetAsync(RejectedTarget, cancellationToken);
        var body = await rejected.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestUriTooLong, rejected.StatusCode);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(
            "414",
            document
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal("application/json", rejected.Content.Headers.ContentType?.ToString());
        Assert.Equal(0, host.Catalog.Calls);
    }

    [Fact]
    public async Task HeadSchemas_Http3TargetAboveTheLimit_ReturnsTheHeadersOfTheRejectedGetWithoutBody()
    {
        // Arrange
        SkipWithoutQuic();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await QuicHost.StartAsync(cancellationToken);
        using var rejected = await host.Client.GetAsync(RejectedTarget, cancellationToken);
        var body = await rejected.Content.ReadAsByteArrayAsync(cancellationToken);
        using var request = CreateHead(RejectedTarget);

        // Act
        using var head = await host.Client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpVersion.Version30, head.Version);
        Assert.Equal(rejected.StatusCode, head.StatusCode);
        Assert.Equal(rejected.Content.Headers.ContentType, head.Content.Headers.ContentType);
        Assert.Equal(body.LongLength, head.Content.Headers.ContentLength);
        Assert.Empty(content);
        Assert.Equal(0, host.Catalog.Calls);
    }

    private static void SkipWithoutQuic() => Assert.SkipUnless(
        (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        && QuicConnection.IsSupported
        && QuicListener.IsSupported,
        "A supported native QUIC provider is required for an HTTP/3 transport probe.");

    private static HttpRequestMessage CreateHead(
        string target
    )
    {
        var request = new HttpRequestMessage(HttpMethod.Head, new Uri(target, UriKind.Relative));
        request.Version = HttpVersion.Version30;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

        return request;
    }

    private sealed class QuicHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly X509Certificate2 _certificate;
        private readonly HttpClientHandler _handler;

        private QuicHost(
            X509Certificate2 certificate,
            WebApplication app,
            DiscoveryGrant catalog
        )
        {
            _certificate = certificate;
            _app = app;
            Catalog = catalog;
            var thumbprint = certificate.Thumbprint;
            _handler = new HttpClientHandler();
            _handler.ServerCertificateCustomValidationCallback = (request, received, _, _)
                => request.RequestUri?.IsLoopback == true && received?.Thumbprint == thumbprint;

            Client = new HttpClient(_handler) { Timeout = Timeout.InfiniteTimeSpan };
            Client.BaseAddress = new Uri(app.Urls.Single());
            Client.DefaultRequestVersion = HttpVersion.Version30;
            Client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
            Client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        }

        internal DiscoveryGrant Catalog { get; }
        internal HttpClient Client { get; }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            _handler.Dispose();
            await _app.StopAndDisposeAsync();
            _certificate.Dispose();
        }

        internal static async Task<QuicHost> StartAsync(
            CancellationToken cancellationToken
        )
        {
            using var key = ECDsa.Create();
            var certificateRequest = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            certificateRequest.CertificateExtensions.Add(san.Build());

            // WHY: TLS judges the certificate against the system clock, so its window spans every run.
            var certificate = certificateRequest.CreateSelfSigned(
                new DateTimeOffset(
                    2000,
                    1,
                    1,
                    0,
                    0,
                    0,
                    TimeSpan.Zero),
                new DateTimeOffset(
                    2099,
                    12,
                    31,
                    0,
                    0,
                    0,
                    TimeSpan.Zero));

            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Services.AddScimTestChallenge();
            builder.Services.AddScimTestTransport();
            builder
                .WebHost
                .UseKestrel(k => k.Listen(
                    IPAddress.Loopback,
                    0,
                    listen =>
                    {
                        listen.Protocols = HttpProtocols.Http3;
                        listen.UseHttps(certificate);
                    }))
                .UseScimKestrelHosting();

            builder.Services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = 17 });
            var catalog = new DiscoveryGrant();
            builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(catalog);
            builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
            var app = builder.Build();
            app
                .MapGroup("/v2")
                .WithScimRequestTargetLimit()
                .MapScimSchemas(allowAnonymous: true);

            await app.StartAsync(cancellationToken);

            return new QuicHost(certificate, app, catalog);
        }
    }

    private sealed class DiscoveryGrant : IScimDiscoveryAccessResolver
    {
        private int _calls;
        internal int Calls => Volatile.Read(ref _calls);

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _calls);

            return ValueTask.FromResult<ScimDiscoveryAccess?>(
                new ScimDiscoveryAccess(
                    "tenant",
                    "source",
                    new Uri("https://scim.example/v2"),
                    schema => schema.Id == ScimIdentitySchemas.User.Id,
                    (_, path) => path != "displayName",
                    resourceTypes: [ScimIdentityResourceTypes.User]));
        }
    }
}
