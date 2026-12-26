using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using EntityTagHeaderValue = System.Net.Http.Headers.EntityTagHeaderValue;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimProxyTransportTests
{
    [Theory]
    [InlineData(SslProtocols.Tls12, "accounts")]
    [InlineData(SslProtocols.Tls12, "memberships")]
    [InlineData(SslProtocols.Tls13, "accounts")]
    [InlineData(SslProtocols.Tls13, "memberships")]
    public async Task GetSchemas_AuthorizedTlsPeer_ReturnsOnlyItsSchemaWithoutTheDeniedField(
        SslProtocols protocol,
        string peer
    )
    {
        // Arrange
        SkipWhenProtocolIsUnavailable(protocol);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DirectPeerHost.StartAsync(cancellationToken);
        using var client = host.CreateClient(peer, protocol);

        // Act
        using var response = await client.GetAsync(host.Schemas, cancellationToken);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resource = Assert.Single(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            OwnSchema(peer)
                .Id,
            resource
                .GetProperty("id")
                .GetString());

        var fields = resource
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(attribute => attribute
                .GetProperty("name")
                .GetString())
            .ToArray();

        Assert.Contains(
            peer == "accounts"
                ? "userName"
                : "members",
            fields);

        Assert.DoesNotContain("displayName", fields);
    }

    [Theory]
    [InlineData(SslProtocols.Tls12, "accounts")]
    [InlineData(SslProtocols.Tls12, "memberships")]
    [InlineData(SslProtocols.Tls13, "accounts")]
    [InlineData(SslProtocols.Tls13, "memberships")]
    public async Task HeadSchema_OwnSchemaWithIfNoneMatchAny_Returns304WithoutBody(
        SslProtocols protocol,
        string peer
    )
    {
        // Arrange
        SkipWhenProtocolIsUnavailable(protocol);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DirectPeerHost.StartAsync(cancellationToken);
        using var client = host.CreateClient(peer, protocol);
        using var head = new HttpRequestMessage(
            HttpMethod.Head,
            new Uri(
                host.Schemas.AbsoluteUri
                + "/"
                + OwnSchema(peer)
                    .Id));

        head.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);

        // Act
        using var result = await client.SendAsync(head, cancellationToken);
        var content = await result.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, result.StatusCode);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData(SslProtocols.Tls12, "accounts")]
    [InlineData(SslProtocols.Tls12, "memberships")]
    [InlineData(SslProtocols.Tls13, "accounts")]
    [InlineData(SslProtocols.Tls13, "memberships")]
    public async Task HeadSchema_SchemaGrantedToTheOtherPeer_Returns404WithoutBodyOrContentLocation(
        SslProtocols protocol,
        string peer
    )
    {
        // Arrange
        SkipWhenProtocolIsUnavailable(protocol);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DirectPeerHost.StartAsync(cancellationToken);
        using var client = host.CreateClient(peer, protocol);
        var other = peer == "accounts"
            ? ScimIdentitySchemas.Group
            : ScimIdentitySchemas.User;

        using var head = new HttpRequestMessage(HttpMethod.Head, new Uri(host.Schemas.AbsoluteUri + "/" + other.Id));
        head.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);

        // Act
        using var result = await client.SendAsync(head, cancellationToken);
        var content = await result.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.Empty(content);
        Assert.Null(result.Content.Headers.ContentLocation);
    }

    [Theory]
    [InlineData(SslProtocols.Tls12)]
    [InlineData(SslProtocols.Tls13)]
    public async Task GetSchemas_ClientCertificateNotPinned_FailsTheRequest(
        SslProtocols protocol
    )
    {
        // Arrange
        SkipWhenProtocolIsUnavailable(protocol);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DirectPeerHost.StartAsync(cancellationToken);
        using var unknown = Certificate();
        using var untrusted = host.CreateClient(unknown, protocol);

        // Act
        var failure = await Record.ExceptionAsync(() => untrusted.GetAsync(host.Schemas, cancellationToken));

        // Assert
        Assert.IsType<HttpRequestException>(failure);
    }

    [Theory]
    [InlineData(SslProtocols.Tls12)]
    [InlineData(SslProtocols.Tls13)]
    public async Task GetSchemas_NoClientCertificate_FailsTheRequest(
        SslProtocols protocol
    )
    {
        // Arrange
        SkipWhenProtocolIsUnavailable(protocol);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DirectPeerHost.StartAsync(cancellationToken);
        using var anonymous = host.CreateClient((X509Certificate2?)null, protocol);

        // Act
        var failure = await Record.ExceptionAsync(() => anonymous.GetAsync(host.Schemas, cancellationToken));

        // Assert
        Assert.IsType<HttpRequestException>(failure);
    }

    private static void SkipWhenProtocolIsUnavailable(
        SslProtocols protocol
    ) => Assert.SkipWhen(
        protocol == SslProtocols.Tls13 && OperatingSystem.IsMacOS(),
        "The .NET 10 macOS TLS backend cannot select TLS 1.3. Run this case on Linux.");

    private static ScimSchemaDefinition OwnSchema(
        string peer
    ) => peer == "accounts"
        ? ScimIdentitySchemas.User
        : ScimIdentitySchemas.Group;

    private sealed class DirectPeerHost : IAsyncDisposable
    {
        private readonly X509Certificate2 _accounts;
        private readonly WebApplication _app;
        private readonly X509Certificate2 _memberships;
        private readonly X509Certificate2 _server;

        private DirectPeerHost(
            X509Certificate2 server,
            X509Certificate2 accounts,
            X509Certificate2 memberships,
            WebApplication app
        )
        {
            _server = server;
            _accounts = accounts;
            _memberships = memberships;
            _app = app;
            Schemas = new Uri(app.Urls.Single() + "/scim/Schemas");
        }

        internal Uri Schemas { get; }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAndDisposeAsync();
            _memberships.Dispose();
            _accounts.Dispose();
            _server.Dispose();
        }

        internal static async Task<DirectPeerHost> StartAsync(
            CancellationToken cancellationToken
        )
        {
            var server = Certificate();
            var accounts = Certificate();
            var memberships = Certificate();
            var accountsData = accounts.RawData;
            var membershipsData = memberships.RawData;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Services.AddScimTestChallenge();
            builder.WebHost.UseKestrel(options => options.Listen(
                IPAddress.Loopback,
                0,
                listen => listen.UseHttps(https =>
                {
                    https.ServerCertificate = server;
                    https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                    https.ClientCertificateValidation = (peer, _, _)
                        => Same(peer, accountsData) || Same(peer, membershipsData);
                })));

            builder.Services.AddSingleton<IScimDiscoveryAccessResolver, CertificateGrants>();
            builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
            var app = builder.Build();
            app.UseScimTransportSecurity();
            app.Use(async (http, next) =>
            {
                var peer = await http.Connection.GetClientCertificateAsync(http.RequestAborted);
                var actor = Same(peer, accountsData)
                    ? "accounts"
                    : Same(peer, membershipsData)
                        ? "memberships"
                        : null;

                if (actor is not null)
                {
                    http.User = new ClaimsPrincipal(
                        new ClaimsIdentity([new Claim(ClaimTypes.Name, actor)], "client-certificate"));
                }

                await next(http);
            });

            app
                .MapGroup("/scim")
                .MapScimSchemas();

            await app.StartAsync(cancellationToken);

            return new DirectPeerHost(server, accounts, memberships, app);
        }

        internal HttpClient CreateClient(
            string peer,
            SslProtocols protocol
        ) => CreateClient(
            peer == "accounts"
                ? _accounts
                : _memberships,
            protocol);

        internal HttpClient CreateClient(
            X509Certificate2? credential,
            SslProtocols protocol
        ) => CreateTlsClient(_server, credential, protocol);
    }
}
