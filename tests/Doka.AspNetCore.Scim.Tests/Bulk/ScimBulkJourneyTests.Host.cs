using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Credentials;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private sealed class BulkReply : IDisposable
    {
        private readonly JsonDocument _body;

        internal BulkReply(
            HttpStatusCode status,
            JsonDocument body
        )
        {
            Status = status;
            _body = body;
        }

        internal HttpStatusCode Status { get; }
        internal JsonElement Root => _body.RootElement;
        internal JsonElement Operations => _body.RootElement.GetProperty(OperationsMember);

        public void Dispose() => _body.Dispose();
    }

    private sealed partial class BulkHost : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new(
            "Data Source=bulk"
            + Guid
                .NewGuid()
                .ToString("N")
            + ";Mode=Memory;Cache=Shared;Default Timeout=0");

        private readonly List<IDisposable> _owned = [];
        private WebApplication? _app;
        private HttpClient? _client;

        private BulkHost() { }

        internal PhaseClock Clock { get; } = new();
        internal Isolation Isolation { get; } = new();
        internal AfterBulkCommit? AfterCommit { get; set; }
        internal HttpClient Client => _client ?? throw new InvalidOperationException("The bulk host is not started.");

        private IServiceProvider Services
            => _app?.Services ?? throw new InvalidOperationException("The bulk host is not started.");

        public async ValueTask DisposeAsync()
        {
            _client?.Dispose();
            if (_app is not null)
            {
                await _app.StopAndDisposeAsync();
            }

            await _connection.DisposeAsync();
            foreach (var owned in _owned)
            {
                owned.Dispose();
            }
        }

        internal static Task<BulkHost> StartAsync(
            CancellationToken cancellationToken
        ) => StartAsync("/scim", null, cancellationToken);

        internal static async Task<BulkHost> StartAsync(
            string mount,
            ScimResourceTypeDefinition[]? resourceTypes,
            CancellationToken cancellationToken
        )
        {
            var host = new BulkHost();
            try
            {
                await host.RunAsync(mount, resourceTypes, null, null, cancellationToken);
                return host;
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }
        }

        internal static async Task<BulkHost> StartAsync(
            Action<WebApplicationBuilder> configure,
            CancellationToken cancellationToken
        )
        {
            var host = new BulkHost();
            try
            {
                await host.RunAsync("/scim", null, configure, null, cancellationToken);
                return host;
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }
        }

        internal static async Task<BulkHost> StartNativeAsync(
            NativeDelivery capture,
            bool tls,
            bool channel,
            CancellationToken cancellationToken
        )
        {
            var host = new BulkHost();
            try
            {
                var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                host._owned.Add(key);
                var certificate = BulkCertificate(key);
                host._owned.Add(certificate);
                host.Isolation.DirectBulkCredentials = channel;
                var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (_, peer, _, errors) => peer is not null
                        && peer.RawDataMemory.Span.SequenceEqual(certificate.RawDataMemory.Span)
                        && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None,
                };

                await host.RunAsync(
                    "/scim",
                    null,
                    builder =>
                    {
                        if (tls)
                        {
                            builder.WebHost.ConfigureKestrel(server => server.Listen(
                                IPAddress.Loopback,
                                0,
                                listen => listen.UseHttps(certificate)));
                        }

                        // WHY: Without the TLS listener the plain listener stays unconfirmed, as RFC 7644
                        // section 7.2 requires the provider to refuse it.
                        builder.Services.AddSingleton<IScimProxyTransportAuthority>(new ScimTestTransport(() => tls));
                        builder.Services
                            .AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();

                        builder.Services.AddSingleton<IScimDeviceCredentialDisclosure>(capture);
                        builder.Services.AddSingleton<IScimEndpointAuthenticationPolicy>(capture);
                        builder.Services.AddSingleton<IScimResourceMapping<HostContext>>(capture);
                        builder.Services.AddSingleton<ScimJournalPolicy, CapturedJournal>();
                    },
                    handler,
                    cancellationToken);

                return host;
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }
        }

        internal async Task<int> ExecuteSqlAsync(
            string sql,
            CancellationToken cancellationToken
        )
        {
            await using var command = _connection.CreateCommand();
            command.CommandText = sql;

            return await command.ExecuteNonQueryAsync(cancellationToken);
        }

        internal Task<BulkReply> PostAsync(
            string operations,
            CancellationToken cancellationToken
        ) => PostAsync(operations, null, cancellationToken);

        internal Task<BulkReply> PostAsync(
            string operations,
            int? failOnErrors,
            CancellationToken cancellationToken
        ) => PostEnvelopeAsync("Bulk", Envelope(operations, failOnErrors), cancellationToken);

        internal async Task<BulkReply> PostEnvelopeAsync(
            string path,
            string envelope,
            CancellationToken cancellationToken
        )
        {
            using var content = new StringContent(envelope, Encoding.UTF8, "application/scim+json");
            return await PostContentAsync(path, content, cancellationToken);
        }

        internal async Task<BulkReply> PostContentAsync(
            string path,
            HttpContent content,
            CancellationToken cancellationToken
        )
        {
            using var response = await Client.PostAsync(path, content, cancellationToken);

            return new BulkReply(
                response.StatusCode,
                JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken)));
        }

        internal Task<JsonDocument> ArrangeAsync(
            string operations,
            CancellationToken cancellationToken
        ) => ArrangeEnvelopeAsync("Bulk", Envelope(operations, null), cancellationToken);

        internal async Task<JsonDocument> ArrangeStatusesAsync(
            string operations,
            string[] statuses,
            CancellationToken cancellationToken
        )
        {
            var document = await ArrangeAsync(operations, cancellationToken);
            var actual = Statuses(document.RootElement.GetProperty("Operations"));
            if (actual.SequenceEqual(statuses))
            {
                return document;
            }

            document.Dispose();
            throw new InvalidOperationException(
                "The arranged bulk operations returned " + string.Join(',', actual) + ".");
        }

        internal async Task<JsonDocument> ArrangeEnvelopeAsync(
            string path,
            string envelope,
            CancellationToken cancellationToken
        )
        {
            using var content = new StringContent(envelope, Encoding.UTF8, "application/scim+json");
            using var response = await Client.PostAsync(path, content, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new InvalidOperationException("The arranged bulk request returned " + response.StatusCode + ".");
            }

            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        }

        internal async Task ArrangeRefusalAsync(
            string path,
            HttpContent content,
            HttpStatusCode expected,
            CancellationToken cancellationToken
        )
        {
            using var response = await Client.PostAsync(path, content, cancellationToken);
            if (response.StatusCode != expected)
            {
                throw new InvalidOperationException(
                    "The arranged request returned " + response.StatusCode + " instead of " + expected + ".");
            }
        }

        internal async Task ArrangeGetAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            using var response = await Client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);
            response.EnsureSuccessStatusCode();
        }

        internal async Task<JsonDocument> GetJsonAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            using var response = await Client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);
            response.EnsureSuccessStatusCode();

            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        }

        internal async Task<TResult> ReadAsync<TResult>(
            Func<HostContext, CancellationToken, Task<TResult>> read,
            CancellationToken cancellationToken
        )
        {
            await using var scope = Services.CreateAsyncScope();
            return await read(scope.ServiceProvider.GetRequiredService<HostContext>(), cancellationToken);
        }

        internal Task<int> CountAsync<TEntity>(
            CancellationToken cancellationToken
        )
            where TEntity : class => ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<TEntity>()
                .CountAsync(callbackCancellationToken),
            cancellationToken);

        internal Task<bool> AnyAsync<TEntity>(
            CancellationToken cancellationToken
        )
            where TEntity : class => ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<TEntity>()
                .AnyAsync(callbackCancellationToken),
            cancellationToken);

        internal async Task<ScimResourceSnapshot?> GetResourceAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            CancellationToken cancellationToken
        )
        {
            await using var lifetime = Services.CreateAsyncScope();

            return await lifetime
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(scope, type, id, cancellationToken);
        }

        private async Task RunAsync(
            string mount,
            ScimResourceTypeDefinition[]? resourceTypes,
            Action<WebApplicationBuilder>? configure,
            HttpMessageHandler? clientHandler,
            CancellationToken cancellationToken
        )
        {
            await _connection.OpenAsync(cancellationToken);
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Services.AddScimTestChallenge();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Services.AddDataProtection();
            builder.Services.AddSingleton<TimeProvider>(Clock);
            builder.Services.AddSingleton(Isolation);
            Isolation.ServiceBase = new Uri("https://bulk.example" + mount);

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            Isolation.ResourceTypes = resourceTypes ?? ScimResourceCatalog.Standard.ResourceTypes.ToArray();
            builder.Services.AddSingleton<IScimBulkHostIsolation>(Isolation);
            builder.Services.AddSingleton<IScimDiscoveryAccessResolver, Access>();
            builder.Services.AddSingleton<IScimProvisioningAccessResolver, Access>();
            builder.Services.AddScimTestChannels(
                new ScimResourceCatalog(Isolation.ResourceTypes),
                caller => (Isolation.Inventory?.Invoke(caller) ?? ("one", "source")).Tenant,
                "one",
                "two");

            builder.Services.AddSingleton(
                new ScimBulkOptions
                {
                    MaxOperations = 2,
                    MaxPayloadBytes = 1024,
                });

            builder.Services.AddDbContext<HostContext>(options =>
            {
                options
                    .UseSqlite(_connection.ConnectionString, provider => provider.UseScim())
                    .UseScimStore("Bulk_");

                if (AfterCommit is { } interceptor)
                {
                    options.AddInterceptors(interceptor);
                }
            });

            builder.Services.AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<HostContext>();

            builder.Services.AddSingleton<IScimEnterpriseEndpointResolver, DeviceRouting>();
            builder.Services.AddSingleton<IScimEndpointAuthenticationPolicy, DeviceRouting>();
            configure?.Invoke(builder);
            var app = builder.Build();
            _app = app;
            app.Use(async (http, next) =>
            {
                var caller = http.Request.Headers.TryGetValue(CallerHeader, out var named)
                    ? named.ToString()
                    : "test-source";

                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, caller)], "test"));

                await next();
            });

            var routes = app.MapGroup(mount);
            routes.MapScimDiscovery();
            routes.MapScimBulk();
            routes.MapScimIdentities(resourceTypes: resourceTypes);
            await using (var scope = app.Services.CreateAsyncScope())
            {
                await scope
                    .ServiceProvider
                    .GetRequiredService<HostContext>()
                    .Database
                    .EnsureCreatedAsync(cancellationToken);
            }

            await app.StartAsync(cancellationToken);
            _client = clientHandler is null
                ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan }
                : new HttpClient(clientHandler) { Timeout = Timeout.InfiniteTimeSpan };

            _client.BaseAddress = new Uri(app.Urls.Single() + mount + "/");
        }

        private static string Envelope(
            string operations,
            int? failOnErrors
        ) => "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:BulkRequest\"],"
            + (failOnErrors.HasValue
                ? "\"failOnErrors\":" + failOnErrors + ","
                : "")
            + "\"Operations\":["
            + operations
            + "]}";

        private static X509Certificate2 BulkCertificate(
            ECDsa key
        )
        {
            var request = new CertificateRequest("CN=loopback", key, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());

            // WHY: TLS judges the certificate against the system clock, so a fixed window spans every run.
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
    }
}
