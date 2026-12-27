using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Doka.Scim.ReferenceHost;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    /// <summary>
    /// A reference host behind authenticated HTTPS on its own MariaDB database, either created by the host
    /// migrations or from the current model, with signed tokens for every configured client.
    /// </summary>
    private sealed class ReferenceHost : IAsyncDisposable
    {
        internal const string PrivateLogin = "o'connor." + ReferenceLogProbe.Marker + "@example.test";
        private readonly WebApplication _app;
        private readonly X509Certificate2 _certificate;
        private readonly MySqlDatabase _container;
        private readonly ECDsaSecurityKey _key;
        private readonly ECDsa _serverKey;
        private readonly ECDsa _signer;
        private readonly HttpClientHandler _transport;

        private ReferenceHost(
            MySqlDatabase container,
            ECDsa signer,
            ECDsaSecurityKey key,
            ECDsa serverKey,
            X509Certificate2 certificate,
            ReferenceLogProbe logProbe,
            ManagerQueryObserver managerQueries,
            WebApplication app
        )
        {
            _container = container;
            _signer = signer;
            _key = key;
            _serverKey = serverKey;
            _certificate = certificate;
            LogProbe = logProbe;
            ManagerQueries = managerQueries;
            _app = app;
            _transport = new HttpClientHandler();
            _transport.ServerCertificateCustomValidationCallback = (_, peer, _, errors) => peer is not null
                && peer.RawDataMemory.Span.SequenceEqual(certificate.RawDataMemory.Span)
                && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None;

            // WHY: The client serves this host only and ends with its one in-process server, so no pooled handler is
            // reused.
            // ReSharper disable once ShortLivedHttpClient
            Client = new HttpClient(_transport) { Timeout = Timeout.InfiniteTimeSpan };
            Client.BaseAddress = new Uri(app.Urls.Single() + "/scim/v2/");
        }

        internal ReferenceLogProbe LogProbe { get; }

        internal ManagerQueryObserver ManagerQueries { get; }

        internal HttpClient Client { get; }

        internal ECDsaSecurityKey Key => _key;

        internal X509Certificate2 Certificate => _certificate;

        internal IServiceProvider Services => _app.Services;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            _transport.Dispose();
            await _app.StopAndDisposeAsync();
            LogProbe.Dispose();
            _certificate.Dispose();
            _serverKey.Dispose();
            _signer.Dispose();
            await _container.DisposeAsync();
        }

        /// <summary>
        /// Starts the host on a new database; a migrated store is created by the host migrations, a current store
        /// from the model. <paramref name="services" /> adds test registrations before the host builds.
        /// </summary>
        internal static async Task<ReferenceHost> StartAsync(
            ReferenceHostTests owner,
            string store,
            IReadOnlyDictionary<string, string?>? settings = null,
            Action<IServiceCollection>? services = null
        )
        {
            var cancellationToken = TestCancellationToken;

            // WHY: The reference host accepts a MariaDB version setting only, so it cannot be configured for MySQL.
            var container = owner._server.CreateMariaDbDatabase("reference_" + store);
            await container.StartAsync(cancellationToken);
            var connection = container.GetConnectionString();
            await using (var context = owner.CreateReferenceContext(connection))
            {
                if (store == "migrated")
                {
                    await context.Database.MigrateAsync(cancellationToken);
                }
                else
                {
                    await context.Database.EnsureCreatedAsync(cancellationToken);
                }
            }

            return await StartAsync(container, connection, owner._server.Tag, (settings, services), cancellationToken);
        }

        private static async Task<ReferenceHost> StartAsync(
            MySqlDatabase container,
            string connection,
            string serverVersion,
            (IReadOnlyDictionary<string, string?>? Values, Action<IServiceCollection>? Services) settings,
            CancellationToken cancellationToken
        )
        {
            var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var key = new ECDsaSecurityKey(signer) { KeyId = "reference-test" };
            var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var serverIdentity = new CertificateRequest("CN=localhost", serverKey, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            serverIdentity.CertificateExtensions.Add(names.Build());

            // WHY: TLS judges the certificate against the system clock, so its window spans every run.
            var certificate = serverIdentity.CreateSelfSigned(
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

            var logProbe = new ReferenceLogProbe();
            var managerQueries = new ManagerQueryObserver();
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddDbContext<ReferenceContext>(options => options.AddInterceptors(managerQueries));
            builder.Logging.AddProvider(logProbe);
            builder.WebHost.UseKestrel(options => options.Listen(
                IPAddress.Loopback,
                0,
                listen => listen.UseHttps(certificate)));

            builder.Configuration.AddInMemoryCollection(ProvisioningSettings(connection, serverVersion));
            if (settings.Values is not null)
            {
                builder.Configuration.AddInMemoryCollection(settings.Values);
            }

            builder.Services.AddScimTestBudget();
            settings.Services?.Invoke(builder.Services);

            builder.Services.PostConfigure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme,
                jwt =>
                {
                    var discovery = new OpenIdConnectConfiguration { Issuer = Issuer };
                    discovery.SigningKeys.Add(key);
                    jwt.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(discovery);
                });

            var app = ReferenceHostApplication.Build(builder);
            await app.StartAsync(cancellationToken);

            return new ReferenceHost(
                container,
                signer,
                key,
                serverKey,
                certificate,
                logProbe,
                managerQueries,
                app);
        }

        internal Task StopAsync(
            CancellationToken cancellationToken
        ) => _app.StopAsync(cancellationToken);

        internal Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string target,
            string subject,
            CancellationToken cancellationToken
        ) => SendAsync(method, target, subject, new SignedRequest(), cancellationToken);

        internal Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string target,
            string subject,
            string? json,
            CancellationToken cancellationToken
        ) => SendAsync(method, target, subject, new SignedRequest { Json = json }, cancellationToken);

        internal async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string target,
            string subject,
            SignedRequest signed,
            CancellationToken cancellationToken
        )
        {
            // WHY: The bearer handler judges token lifetimes against the system clock, so tokens are issued now.
            var issued = signed.ValidFrom ?? DateTime.UtcNow;
            var claims = new Dictionary<string, object> { ["sub"] = subject };
            if (signed.ScopeClaim is not null)
            {
                claims["scope"] = signed.ScopeClaim;
            }

            if (signed.ConflictingInventoryHints)
            {
                claims["tenant"] = "tenant-a";
                claims["source"] = "directory";
            }

            var jwt = new JsonWebTokenHandler().CreateToken(
                new SecurityTokenDescriptor
                {
                    Issuer = signed.TokenIssuer,
                    Audience = signed.TokenAudience,
                    IssuedAt = issued,
                    NotBefore = issued,
                    Expires = issued.AddMinutes(2),
                    SigningCredentials = new SigningCredentials(
                        signed.SigningKey ?? _key,
                        SecurityAlgorithms.EcdsaSha256),
                    Claims = claims,
                });

            using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            if (signed.ConflictingInventoryHints)
            {
                request.Headers.Add("X-Tenant-Id", "tenant-a");
                request.Headers.Add("X-Source-Id", "directory");
            }

            if (signed.IfNoneMatch is not null)
            {
                request.Headers.IfNoneMatch.Add(signed.IfNoneMatch);
            }

            if (signed.Prefer is not null)
            {
                request.Headers.Add("Prefer", signed.Prefer);
            }

            if (signed.Json is not null)
            {
                request.Content = new StringContent(signed.Json, Encoding.UTF8, signed.MediaType);
            }

            return await Client.SendAsync(request, cancellationToken);
        }

        private static Dictionary<string, string?> ProvisioningSettings(
            string connection,
            string serverVersion
        )
        {
            var settings = new Dictionary<string, string?>
            {
                ["Authentication:Authority"] = Issuer,
                ["Authentication:Audience"] = Audience,
                ["ConnectionStrings:Scim"] = connection,
                ["Scim:MariaDbVersion"] = serverVersion,
                ["Scim:ServiceBase"] = "https://service.example/scim/v2",
            };

            ConfigureClient(settings, 0, "writer", "tenant-a", true);
            ConfigureClient(settings, 1, "reader", "tenant-a", false);
            settings["Scim:Clients:1:Write:0"] = ScimIdentitySchemas.User.Id + ":password";
            ConfigureClient(settings, 2, "foreign", "tenant-b", false);
            ConfigureClient(settings, 3, "importer", "tenant-a", false, "csv");
            ConfigureClient(settings, 4, "foreign-writer", "tenant-b", true);
            ConfigureClient(settings, 5, "csv-writer", "tenant-a", true, "csv");
            ConfigureClient(settings, 7, "scoped-writer", "tenant-a", true);
            settings["Scim:Clients:7:WriteScope"] = "scim.write";
            ConfigureRegistrationClients(settings);
            ConfigureManagerClients(settings);
            ConfigureGroupClients(settings);
            ConfigureRestClient(settings);
            foreach (var index in new[] { 1, 2, 3 })
            {
                settings[$"Scim:Clients:{index}:Operations:1"] = "Search";
            }

            settings["Scim:Clients:2:Read:3"] = "urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig:schemas";

            return settings;
        }

        private static void ConfigureRegistrationClients(
            Dictionary<string, string?> settings
        )
        {
            ConfigureClient(settings, 6, "registration-service", "tenant-a", false, "registration");
            settings["Scim:Clients:6:Operations:0"] = "Create";
            settings["Scim:Clients:6:Write:0"] = ScimIdentitySchemas.User.Id + ":userName";
            settings["Scim:Clients:6:Write:1"] = ScimIdentitySchemas.User.Id + ":active";
            ConfigureClient(settings, 8, "west-registration", "tenant-b", false, "registration");
            settings["Scim:Clients:8:Operations:0"] = "Create";
            settings["Scim:Clients:8:Write:0"] = ScimIdentitySchemas.User.Id + ":userName";
            settings["Scim:Clients:8:Write:1"] = ScimIdentitySchemas.User.Id + ":active";
            ConfigureClient(settings, 9, "registration-verifier", "tenant-a", false, "registration");
            settings["Scim:Clients:9:Operations:0"] = "Patch";
            settings["Scim:Clients:9:Write:0"] = ScimIdentitySchemas.User.Id + ":active";
        }

        private static void ConfigureManagerClients(
            Dictionary<string, string?> settings
        )
        {
            ConfigureClient(settings, 12, "manager-writer", "tenant-a", true);
            var enterprise = ScimIdentitySchemas.EnterpriseUser.Id + ":manager";
            settings["Scim:Clients:12:Read:4"] = enterprise;
            settings["Scim:Clients:12:Read:5"] = enterprise + ".value";
            settings["Scim:Clients:12:Read:6"] = enterprise + ".displayName";
            settings["Scim:Clients:12:Operations:4"] = "Search";
            ConfigureClient(settings, 13, "manager-limited", "tenant-a", false);
            settings["Scim:Clients:13:Operations:1"] = "Search";
            settings["Scim:Clients:13:Read:3"] = enterprise;
            settings["Scim:Clients:13:Read:4"] = enterprise + ".value";
            settings["Scim:Clients:13:Read:5"] = enterprise + ".displayName";
            settings["Scim:Clients:12:Write:3"] = enterprise;
            settings["Scim:Clients:12:Write:4"] = enterprise + ".value";
        }

        private static void ConfigureGroupClients(
            Dictionary<string, string?> settings
        )
        {
            ConfigureClient(settings, 11, "group-only", "tenant-a", true);
            settings["Scim:Clients:11:ResourceTypes:0"] = "Group";
            settings["Scim:Clients:11:Write:3"] = ScimIdentitySchemas.Group.Id + ":displayName";
            settings["Scim:Clients:11:Read:4"] = ScimIdentitySchemas.Group.Id + ":id";
            settings["Scim:Clients:11:Read:5"] = ScimIdentitySchemas.Group.Id + ":schemas";
            ConfigureClient(settings, 10, "bulk-writer", "tenant-a", true);
            settings["Scim:Clients:10:Operations:4"] = "Replace";
            settings["Scim:Clients:10:Read:4"] = ScimIdentitySchemas.User.Id + ":groups";
            settings["Scim:Clients:10:Read:5"] = ScimIdentitySchemas.User.Id + ":groups.value";
            settings["Scim:Clients:10:Read:6"] = ScimIdentitySchemas.User.Id + ":groups.type";
            var groupSchema = ScimIdentitySchemas.Group.Id + ":";
            settings["Scim:Clients:10:Read:7"] = groupSchema + "id";
            settings["Scim:Clients:10:Read:8"] = groupSchema + "members";
            settings["Scim:Clients:10:Read:9"] = groupSchema + "members.value";
            settings["Scim:Clients:10:Read:10"] = groupSchema + "schemas";
            settings["Scim:Clients:10:Write:3"] = groupSchema + "displayName";
            settings["Scim:Clients:10:Write:4"] = groupSchema + "members";
            settings["Scim:Clients:10:Write:5"] = groupSchema + "members.value";
        }

        /// <summary>Creates a user through the given client and returns its id; the creation must succeed.</summary>
        internal async Task<string> CreateAsync(
            string route,
            string subject,
            string json
        )
        {
            using var created = await SendAsync(HttpMethod.Post, route, subject, json, TestCancellationToken);
            created.EnsureSuccessStatusCode();
            using var document = await ParseAsync(created, TestCancellationToken);

            return document
                    .RootElement
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created resource has no id.");
        }

        /// <summary>Creates alice with the display name Private and a second user with a private login.</summary>
        internal async Task<PasswordUsers> CreatePasswordUsersAsync()
        {
            var first = await CreateAsync("Users", "writer", PasswordUser("alice", "Private"));
            var second = await CreateAsync("Users", "writer", PasswordUser(PrivateLogin, null));

            return new PasswordUsers(first, second, PrivateLogin);
        }

        /// <summary>Reads from the reference store in a scope of its own.</summary>
        internal async Task<T> ReadStoreAsync<T>(
            Func<ReferenceContext, Task<T>> read
        )
        {
            await using var scope = Services.CreateAsyncScope();
            return await read(scope.ServiceProvider.GetRequiredService<ReferenceContext>());
        }

        internal Task<(int Users, int Journal)> CountTracesAsync() => ReadStoreAsync(async db => (await db
            .Set<ScimUser>()
            .CountAsync(TestCancellationToken), await db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken)));

        internal static string PasswordUser(
            string userName,
            string? displayName
        ) => displayName is null
            ? JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName,
                    password = AssignedPasswordText,
                })
            : JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName,
                    displayName,
                    password = AssignedPasswordText,
                });

        internal static async Task<JsonDocument> ParseAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken
        ) => JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        internal sealed record SignedRequest
        {
            internal string TokenAudience { get; init; } = Audience;
            internal string? Json { get; init; }
            internal string TokenIssuer { get; init; } = Issuer;
            internal bool ConflictingInventoryHints { get; init; }
            internal DateTime? ValidFrom { get; init; }
            internal string? ScopeClaim { get; init; }
            internal SecurityKey? SigningKey { get; init; }
            internal EntityTagHeaderValue? IfNoneMatch { get; init; }
            internal string? Prefer { get; init; }
            internal string MediaType { get; init; } = "application/scim+json";
        }

        internal sealed record PasswordUsers(
            string FirstId,
            string SecondId,
            string Login
        )
        {
            internal string Resource => "Users/" + FirstId;
        }
    }
}
