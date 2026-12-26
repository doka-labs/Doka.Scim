using System.IO;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private sealed class SetHost : IAsyncDisposable
    {
        private readonly string _db = Path.Combine(
            Path.GetTempPath(),
            Guid
                .NewGuid()
                .ToString("N")
            + ".db");

        private readonly ECDsa _tls = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private WebApplication? _app;
        private X509Certificate2? _certificate;
        private HttpClient? _client;
        private AsyncServiceScope? _scope;

        private SetHost(
            QueryTrackingBehavior tracking
        )
        {
            Tracking = tracking;
            Authority = new Authority(Key);
        }

        internal Clock Clock { get; } = new();
        internal ECDsa Signer { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        internal Authority Authority { get; }
        internal ScimTestLog Log { get; } = new();
        internal ScimAccessRecorder Audit { get; } = new();

        private ScimSetTransportOptions Options { get; init; } = new()
        {
            PollTimeout = TimeSpan.FromMilliseconds(100),
        };

        internal ClaimsPrincipal Actor { get; } = Authority.Principal("normal");
        private QueryTrackingBehavior Tracking { get; }
        internal ECDsaSecurityKey Key => new(Signer);
        internal SigningCredentials Signing => new(Key, SecurityAlgorithms.EcdsaSha256);
        internal HttpClient Client => _client ?? throw new InvalidOperationException("The SET host is not started.");
        internal IServiceProvider Services => App.Services;
        internal ScimSetFeedService Feeds => Scoped<ScimSetFeedService>();
        internal ScimSetTransport Transport => Scoped<ScimSetTransport>();
        internal IScimSetStore Sets => Scoped<IScimSetStore>();
        internal IScimPushStore Pushes => Scoped<IScimPushStore>();
        internal IScimResourceService Resources => Scoped<IScimResourceService>();
        internal Host Db => Scoped<Host>();
        private WebApplication App => _app ?? throw new InvalidOperationException("The SET host is not started.");

        public async ValueTask DisposeAsync()
        {
            _client?.Dispose();
            if (_scope is { } scope)
            {
                await scope.DisposeAsync();
            }

            if (_app is not null)
            {
                await _app.StopAndDisposeAsync();
            }

            _certificate?.Dispose();
            _tls.Dispose();
            Signer.Dispose();
            File.Delete(_db);
        }

        internal static Task<SetHost> StartAsync(
            CancellationToken cancellationToken
        ) => StartAsync(QueryTrackingBehavior.TrackAll, cancellationToken);

        internal static Task<SetHost> StartAsync(
            QueryTrackingBehavior tracking,
            CancellationToken cancellationToken
        ) => StartAsync(
            tracking,
            new ScimSetTransportOptions { PollTimeout = TimeSpan.FromMilliseconds(100) },
            cancellationToken);

        internal static Task<SetHost> StartAsync(
            QueryTrackingBehavior tracking,
            ScimSetTransportOptions transport,
            CancellationToken cancellationToken
        ) => StartAsync(new SetHost(tracking) { Options = transport }, cancellationToken);

        /// <summary>Starts a provider whose SET delivery uses the given limits and lifetimes.</summary>
        internal static Task<SetHost> StartAsync(
            ScimSetTransportOptions options,
            CancellationToken cancellationToken
        ) => StartAsync(new SetHost(QueryTrackingBehavior.TrackAll) { Options = options }, cancellationToken);

        private static async Task<SetHost> StartAsync(
            SetHost host,
            CancellationToken cancellationToken
        )
        {
            try
            {
                await host.RunAsync(cancellationToken);
                return host;
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }
        }

        internal T Scoped<T>()
            where T : notnull
        {
            _scope ??= App.Services.CreateAsyncScope();
            return _scope.Value.ServiceProvider.GetRequiredService<T>();
        }

        internal Uri Address(
            string scheme
        ) => App
            .Urls
            .Select(value => new Uri(value))
            .Single(value => value.Scheme == scheme);

        internal Task<string> PublishAsync(
            string feedId,
            string transaction,
            string subject,
            CancellationToken cancellationToken
        ) => Feeds.PublishAsync(
            Actor,
            feedId,
            transaction,
            subject,
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            Clock.GetUtcNow(),
            cancellationToken);

        internal async Task<ScimSetFeedGrant> GrantAsync(
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        ) => await Authority.ResolveAsync(Actor, feedId, operation, cancellationToken)
            ?? throw new InvalidOperationException("The feed " + feedId + " is not granted.");

        internal async Task<string> OriginalAsync(
            string feedId,
            string id,
            CancellationToken cancellationToken
        ) => await Feeds.RecoverAsync(Actor, feedId, false, id, cancellationToken)
            ?? throw new InvalidOperationException("The original of " + id + " is not recoverable.");

        internal async Task<HttpResponseMessage> PostJsonAsync(
            string path,
            string json,
            CancellationToken cancellationToken
        )
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            return await Client.PostAsync(new Uri(path, UriKind.Relative), content, cancellationToken);
        }

        internal async Task<HttpResponseMessage> PostSetAsync(
            string token,
            CancellationToken cancellationToken
        )
        {
            using var content = new StringContent(token, Encoding.ASCII, "application/secevent+jwt");

            return await Client.PostAsync(
                new Uri("/Events/account/Push", UriKind.Relative),
                content,
                cancellationToken);
        }

        internal ServiceProvider SecondPublisher() => Publisher(true);

        /// <summary>Builds a second publisher whose SET client keeps the handler that the provider registers.</summary>
        internal ServiceProvider PlatformClientPublisher() => Publisher(false);

        /// <summary>
        ///     Builds a second publisher whose platform trusts the certificate of the receiver as its own root, so only
        ///     the name in the certificate decides.
        /// </summary>
        internal ServiceProvider PrivateRootPublisher() => Publisher(false, PrivateRootHandler);

        private SocketsHttpHandler PrivateRootHandler()
        {
            var policy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck,
            };

            policy.CustomTrustStore.Add(
                _certificate ?? throw new InvalidOperationException("The SET host is not started."));

            return new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = policy },
            };
        }

        private ServiceProvider Publisher(
            bool trustsTheTestCertificate,
            Func<HttpMessageHandler>? handler = null
        )
        {
            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services.AddLogging();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(App.Services.GetRequiredService<IDataProtectionProvider>());
            services.AddDbContext<Host>(options => options
                .UseSqlite("Data Source=" + _db + ";Pooling=False;Default Timeout=0", provider => provider.UseScim())
                .UseScimStore("Set_"));

            services.AddScimResourceStore<Host>();
            services.AddSingleton<IScimSetFeedAuthority>(Authority);
            services.AddScimProvider();
            var client = services.AddHttpClient("Doka.Scim.SET");
            if (trustsTheTestCertificate)
            {
                client.ConfigurePrimaryHttpMessageHandler((primary, _) => TrustFixture(primary));
            }
            else if (handler is not null)
            {
                client.ConfigurePrimaryHttpMessageHandler(handler);
            }

            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }

        private async Task RunAsync(
            CancellationToken cancellationToken
        )
        {
            var request = new CertificateRequest("CN=scim-receiver.example", _tls, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());

            // WHY: TLS judges the certificate against the system clock, so the window spans every run.
            var certificate = request.CreateSelfSigned(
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

            _certificate = certificate;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Services.AddScimTestChallenge();
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(Log);
            builder.WebHost.UseKestrel(options =>
            {
                options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate));
                options.Listen(IPAddress.Loopback, 0);
            });

            builder.Services.AddSingleton<TimeProvider>(Clock);
            builder.Services.AddDbContext<Host>(options => options
                .UseSqlite("Data Source=" + _db + ";Pooling=False;Default Timeout=0", provider => provider.UseScim())
                .UseScimStore("Set_")
                .UseQueryTrackingBehavior(Tracking));

            builder.Services.AddScimResourceStore<Host>();
            builder.Services.AddSingleton<IScimResourceMapping<Host>>(Authority);
            builder.Services.AddSingleton<IScimSetFeedAuthority>(Authority);
            builder.Services.AddSingleton<IScimAccessAudit>(Audit);
            builder.Services.AddSingleton<IScimPublicationSubscriptions>(Authority);
            builder.Services.AddSingleton<IScimPublicationCorrectionAuthority>(Authority);
            builder.Services.AddScimProvider();
            builder.Services.AddSingleton(Options);

            builder
                .Services
                .AddHttpClient("Doka.Scim.SET")
                .ConfigurePrimaryHttpMessageHandler((handler, _) => TrustFixture(handler));

            builder.Services.AddSingleton<IScimPushFeedDirectory>(Authority);
            var app = builder.Build();
            _app = app;
            app.Use(async (http, next) =>
            {
                if (http.Request.Headers.TryGetValue("X-Test-Reported-Scheme", out var scheme))
                {
                    http.Request.Scheme = scheme.ToString();
                }

                if (http.Request.Headers.TryGetValue("X-Test-Reported-Handshake", out var handshake))
                {
                    http.Features.Set(
                        ScimTestTlsHandshake.For(
                            (SslProtocols)int.Parse(handshake.ToString(), CultureInfo.InvariantCulture)));
                }

                http.User = Authority.Principal(
                    http
                        .Request
                        .Headers["X-Test-Principal"]
                        .ToString());

                if (http.Request.Headers.TryGetValue("X-Test-Token-Expires", out var expires))
                {
                    http
                        .User
                        .Identities
                        .First()
                        .AddClaims(
                        [
                            new Claim("iss", "https://issuer.example"),
                            new Claim("aud", "scim"),
                            new Claim("exp", expires.ToString()),
                        ]);
                }

                if (Authority.PushHandler is { } push
                    && Assert
                        .IsType<string>(http.Request.Path.Value, exactMatch: false)
                        .EndsWith("/Push", StringComparison.Ordinal))
                {
                    await push(http);
                    return;
                }

                if (Authority.PollHandler is { } poll
                    && Assert
                        .IsType<string>(http.Request.Path.Value, exactMatch: false)
                        .EndsWith("/Poll", StringComparison.Ordinal))
                {
                    await poll(http);
                    return;
                }

                await next();
            });

            app.MapScimSetDelivery();
            await using (var di = app.Services.CreateAsyncScope())
            {
                await di
                    .ServiceProvider
                    .GetRequiredService<Host>()
                    .Database
                    .EnsureCreatedAsync(cancellationToken);
            }

            await app.StartAsync(cancellationToken);
            Authority.Endpoint = Address("https");
            _client = new HttpClient(ClientHandler())
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = Authority.Endpoint,
            };

            _client.DefaultRequestHeaders.Add("X-Test-Principal", "normal");
        }

        /// <summary>Creates a client of the TLS endpoint that negotiates only the given protocol version.</summary>
        internal HttpClient CreateClient(
            SslProtocols protocol
        )
        {
            var handler = ClientHandler();
            handler.SslProtocols = protocol;
            var client = new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = Authority.Endpoint,
            };

            client.DefaultRequestHeaders.Add("X-Test-Principal", "normal");

            return client;
        }

        private HttpClientHandler ClientHandler() => new()
        {
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = IsFixtureCertificate,
        };

        private void TrustFixture(
            HttpMessageHandler handler
        ) => Assert.IsType<HttpClientHandler>(handler)
            .ServerCertificateCustomValidationCallback = IsFixtureCertificate;

        // WHY: The fixture certificate is self-signed. Everything else of the provider's own handler stays in place, so
        // the tests cover its redirect, cookie and protocol settings.
        private bool IsFixtureCertificate(
            HttpRequestMessage request,
            X509Certificate2? peer,
            X509Chain? chain,
            SslPolicyErrors errors
        ) => peer is not null
            && _certificate is not null
            && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0
            && peer
                .RawData
                .AsSpan()
                .SequenceEqual(_certificate.RawData);
    }
}
