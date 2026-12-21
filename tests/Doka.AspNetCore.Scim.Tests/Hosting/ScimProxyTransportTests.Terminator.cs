using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimProxyTransportTests
{
    [Fact]
    public async Task GetResource_ForwardedProtoFromPeerOtherThanTheTerminator_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var origin = await TerminatedOrigin.StartAsync(cancellationToken);
        using var forged = new HttpRequestMessage(HttpMethod.Get, origin.BackendResource);
        forged.Headers.Add("X-Forwarded-Proto", "https");

        // Act
        using var denied = await origin.Caller.SendAsync(forged, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task GetResource_ForwardedByTheTerminatorFromAnHttpsRequest_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var origin = await TerminatedOrigin.StartAsync(cancellationToken);
        await origin.StartEdgeAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin.EdgeAddress("https") + "/resource"));
        request.Headers.Add("X-Forwarded-Proto", "https");

        // Act
        using var response = await origin.Caller.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetResource_TerminatorReachedOverPlainHttp_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var origin = await TerminatedOrigin.StartAsync(cancellationToken);
        await origin.StartEdgeAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin.EdgeAddress("http") + "/resource"));
        request.Headers.Add("X-Forwarded-Proto", "https");

        // Act
        using var response = await origin.Caller.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private sealed class TerminatedOrigin : IAsyncDisposable
    {
        private readonly HttpClient _authorized;
        private readonly WebApplication _backend;
        private readonly X509Certificate2 _proxyPeer;
        private readonly X509Certificate2 _server;
        private WebApplication? _edge;

        private TerminatedOrigin(
            X509Certificate2 server,
            X509Certificate2 proxyPeer,
            WebApplication backend
        )
        {
            _server = server;
            _proxyPeer = proxyPeer;
            _backend = backend;
            _authorized = CreateTlsClient(server, proxyPeer);
            Caller = CreateTlsClient(server);
            BackendResource = new Uri(backend.Urls.Single() + "/resource");
        }

        internal HttpClient Caller { get; }
        internal Uri BackendResource { get; }

        public async ValueTask DisposeAsync()
        {
            if (_edge is not null)
            {
                await _edge.StopAndDisposeAsync();
            }

            await _backend.StopAndDisposeAsync();
            _authorized.Dispose();
            Caller.Dispose();
            _proxyPeer.Dispose();
            _server.Dispose();
        }

        internal static async Task<TerminatedOrigin> StartAsync(
            CancellationToken cancellationToken
        )
        {
            var server = Certificate();
            var proxyPeer = Certificate();
            var proxyPeerData = proxyPeer.RawData;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestChallenge();
            builder.WebHost.UseKestrel(options => options.Listen(
                IPAddress.Loopback,
                0,
                listen => listen.UseHttps(https =>
                {
                    https.ServerCertificate = server;
                    https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                    https.ClientCertificateValidation = (cert, _, _) => Same(cert, proxyPeerData);
                })));

            builder.Services.AddSingleton<IScimProxyTransportAuthority>(new PinnedPeer(proxyPeerData));
            var backend = builder.Build();
            backend.UseScimTransportSecurity();
            backend.MapGet("/resource", () => "protected");
            await backend.StartAsync(cancellationToken);

            return new TerminatedOrigin(server, proxyPeer, backend);
        }

        internal async Task StartEdgeAsync(
            CancellationToken cancellationToken
        )
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestChallenge();
            builder.WebHost.UseKestrel(options =>
            {
                options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(_server));
                options.Listen(IPAddress.Loopback, 0);
            });

            var edge = builder.Build();
            edge.UseScimTransportSecurity();
            edge.MapGet(
                "/resource",
                async (CancellationToken requestCancellationToken) =>
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, BackendResource);
                    request.Headers.Add("X-Forwarded-Proto", "https");
                    using var response = await _authorized.SendAsync(request, requestCancellationToken);

                    return Results.StatusCode((int)response.StatusCode);
                });

            _edge = edge;
            await edge.StartAsync(cancellationToken);
        }

        internal string EdgeAddress(
            string scheme
        ) => (_edge ?? throw new InvalidOperationException("The edge host has not been started.")).Urls.Single(address
            => new Uri(address).Scheme == scheme);
    }
}
