using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Http;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const string FeedId = "tenant-a-events";
    private const string FeedAudience = "https://receiver.example/events";
    private const string FeedToken = "receiver-token";
    private const string ServiceBase = "https://service.example/scim/v2";

    /// <summary>The signing key file and the data protection key directory of a host with security events.</summary>
    private sealed class EventMaterial : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("reference-events-");
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        internal EventMaterial()
        {
            File.WriteAllText(KeyFile, _signer.ExportPkcs8PrivateKeyPem());
        }

        internal string KeyFile => Path.Combine(_directory.FullName, "signing.pem");

        private string KeyDirectory => Path.Combine(_directory.FullName, "keys");

        internal SecurityKey VerificationKey => new ECDsaSecurityKey(_signer);

        public void Dispose()
        {
            _signer.Dispose();
            _directory.Delete(recursive: true);
        }

        /// <summary>Returns the settings that switch on asynchronous requests in request mode.</summary>
        internal Dictionary<string, string?> Async() => new()
        {
            ["Scim:SecurityEvents:SigningKey"] = KeyFile,
            ["Scim:SecurityEvents:AsyncRequest"] = "request",
            ["Scim:DataProtection:KeyDirectory"] = KeyDirectory,
        };

        /// <summary>Returns the settings of one feed that serves the writer's channel and pushes to the endpoint.</summary>
        internal Dictionary<string, string?> Feed(
            Uri endpoint
        ) => new()
        {
            ["Scim:SecurityEvents:SigningKey"] = KeyFile,
            ["Scim:DataProtection:KeyDirectory"] = KeyDirectory,
            ["Scim:SecurityEvents:Feeds:0:Id"] = FeedId,
            ["Scim:SecurityEvents:Feeds:0:Client"] = "writer",
            ["Scim:SecurityEvents:Feeds:0:Endpoint"] = endpoint.AbsoluteUri,
            ["Scim:SecurityEvents:Feeds:0:Audience"] = FeedAudience,
            ["Scim:SecurityEvents:Feeds:0:Token"] = FeedToken,
        };
    }

    /// <summary>An RFC 8935 push receiver over HTTPS on the loopback address that acknowledges every SET.</summary>
    private sealed class SetReceiver : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly X509Certificate2 _certificate;
        private readonly ECDsa _key;
        private readonly Channel<ReceivedSet> _received = Channel.CreateUnbounded<ReceivedSet>();

        private SetReceiver()
        {
            _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=receiver", _key, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());

            // WHY: TLS judges the certificate against the system clock, so its window spans every run.
            _certificate = request.CreateSelfSigned(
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
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(options => options.Listen(
                IPAddress.Loopback,
                0,
                listen => listen.UseHttps(_certificate)));

            _app = builder.Build();
            _app.MapPost("/events", ReceiveAsync);
        }

        internal Uri Endpoint => new(_app.Urls.Single() + "/events");

        public async ValueTask DisposeAsync()
        {
            await _app.StopAndDisposeAsync();
            _certificate.Dispose();
            _key.Dispose();
        }

        internal static async Task<SetReceiver> StartAsync(
            CancellationToken cancellationToken
        )
        {
            var receiver = new SetReceiver();
            await receiver._app.StartAsync(cancellationToken);

            return receiver;
        }

        /// <summary>
        ///     Lets the host's SET client trust this receiver's certificate; the client keeps the TLS versions and the
        ///     redirect and cookie settings of the provider.
        /// </summary>
        internal void Trust(
            IServiceCollection services
        )
        {
            var certificate = _certificate;
            services.PostConfigure<HttpClientFactoryOptions>(
                "Doka.Scim.SET",
                options => options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler =
                    new HttpClientHandler
                    {
                        AllowAutoRedirect = false,
                        UseCookies = false,
                        SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ServerCertificateCustomValidationCallback = (_, peer, _, errors) => peer is not null
                            && peer.RawDataMemory.Span.SequenceEqual(certificate.RawDataMemory.Span)
                            && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None,
                    }));
        }

        /// <summary>Waits for the next SET the receiver acknowledged.</summary>
        internal ValueTask<ReceivedSet> NextAsync(
            CancellationToken cancellationToken
        ) => _received.Reader.ReadAsync(cancellationToken);

        private async Task ReceiveAsync(
            HttpContext http
        )
        {
            using var reader = new StreamReader(http.Request.Body, Encoding.ASCII);
            var token = await reader.ReadToEndAsync(http.RequestAborted);
            await _received.Writer.WriteAsync(
                new ReceivedSet(http.Request.Headers.Authorization.ToString(), http.Request.ContentType, token),
                http.RequestAborted);

            http.Response.StatusCode = StatusCodes.Status202Accepted;
        }
    }

    private sealed record ReceivedSet(
        string Authorization,
        string? ContentType,
        string Token
    );
}
