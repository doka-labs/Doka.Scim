using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimProxyTransportTests
{
    private static X509Certificate2 Certificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=loopback", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        // WHY: TLS judges the certificate against the system clock, so the window spans every run.
        return request.CreateSelfSigned(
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
    }

    private static HttpClient CreateTlsClient(
        X509Certificate2 server,
        X509Certificate2? credential = null,
        SslProtocols protocol = SslProtocols.None
    )
    {
        var expectedServer = server.RawData;
        var handler = new HttpClientHandler
        {
            SslProtocols = protocol,
            ServerCertificateCustomValidationCallback = (_, peer, _, errors) => Same(peer, expectedServer)
                && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None,
        };

        if (credential is not null)
        {
            handler.ClientCertificates.Add(credential);
        }

        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static bool Same(
        X509Certificate2? certificate,
        byte[] expected
    ) => certificate is not null && certificate.RawDataMemory.Span.SequenceEqual(expected);

    private sealed class CertificateGrants : IScimDiscoveryAccessResolver
    {
        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            var type = caller.Identity?.Name switch
            {
                "accounts" => ScimIdentityResourceTypes.User,
                "memberships" => ScimIdentityResourceTypes.Group,
                _ => null,
            };

            return ValueTask.FromResult(
                type is null
                    ? null
                    : new ScimDiscoveryAccess(
                        "tenant",
                        type.Name,
                        new Uri("https://scim.example/scim"),
                        schema => schema.Id == type.BaseSchema.Id,
                        (_, path) => path != "displayName",
                        resourceTypes: [type]));
        }
    }

    private sealed class PinnedPeer : IScimProxyTransportAuthority
    {
        private readonly byte[] _peer;

        public PinnedPeer(
            byte[] peer
        )
        {
            _peer = peer;
        }

        public async Task<bool> AcceptAsync(
            HttpContext context,
            CancellationToken cancellationToken
        ) => Same(await context.Connection.GetClientCertificateAsync(cancellationToken), _peer)
            && context.Request.Headers["X-Forwarded-Proto"] is ["https"];
    }
}
