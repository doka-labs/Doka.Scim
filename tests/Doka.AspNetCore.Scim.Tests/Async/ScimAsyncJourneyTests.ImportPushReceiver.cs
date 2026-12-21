using System.IO;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private sealed class ImportPushReceiver : IAsyncDisposable
    {
        private readonly WebApplication _host;

        private ImportPushReceiver(
            WebApplication host
        )
        {
            _host = host;
        }

        internal ConcurrentQueue<(string Feed, string Id, string Token)> Received { get; } = new();

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        internal static async Task<ImportPushReceiver> StartAsync(
            X509Certificate2 certificate,
            Authority authority,
            CancellationToken cancellationToken
        )
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestChallenge();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(options => options.Listen(
                IPAddress.Loopback,
                0,
                listen => listen.UseHttps(certificate)));

            var app = builder.Build();
            var receiver = new ImportPushReceiver(app);
            var credential = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            app.MapPost(
                "/{feed}",
                async (HttpContext http, string feed) =>
                {
                    if (http.Request.Headers.Authorization != "Bearer " + credential)
                    {
                        return Results.Unauthorized();
                    }

                    RequireOutcome(
                        "application/secevent+jwt",
                        http
                            .Request
                            .ContentType
                            ?.Split(';')[0]);

                    using var reader = new StreamReader(http.Request.Body);
                    var compact = await reader.ReadToEndAsync(http.RequestAborted);
                    var claims = await ScimSetCodec.VerifyAsync(
                        compact,
                        Authority.Issuer,
                        Authority.Audience,
                        authority.Key);

                    receiver.Received.Enqueue(
                        (feed, Assert.IsType<string>(
                            claims
                                .GetProperty("jti")
                                .GetString(),
                            exactMatch: false), compact));

                    return Results.StatusCode(202);
                });

            await app.StartAsync(cancellationToken);
            authority.ImportPushPeer = new ScimSetPeer(
                new Uri(app.Urls.Single()),
                (request, _) =>
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
                    return Task.CompletedTask;
                });

            return receiver;
        }
    }
}
