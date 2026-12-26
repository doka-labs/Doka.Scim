using System.Net.Http.Headers;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Importing;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    /// <summary>The outcome of one HTTP call to the SCIM endpoint after a file run.</summary>
    private sealed record Reply(
        HttpStatusCode Status,
        JsonElement Body,
        EntityTagHeaderValue? ETag
    );

    /// <summary>
    /// A SCIM endpoint over HTTP next to the file channel <c>hr-file</c> of the same inventory: the file writes
    /// through the SCIM operations, and a SCIM client reads the result over HTTP.
    /// </summary>
    private sealed class FileHttpHost : IAsyncDisposable
    {
        internal const string ServiceBase = "https://scim.example/scim/";

        private const string Tenant = "file-http";
        private const string FileChannel = "hr-file";
        private readonly ScimLocalAdmission _admission = new(new ScimAdmissionOptions(), TimeProvider.System);
        private readonly WebApplication _app;

        private readonly ScimResourceCatalog _catalog;
        private readonly HttpClient _client;
        private readonly ScimAdapterHost _host;
        private readonly CancellationToken _token;

        private FileHttpHost(
            ScimAdapterHost host,
            WebApplication app,
            ScimResourceCatalog catalog,
            CancellationToken token
        )
        {
            _host = host;
            _catalog = catalog;
            _app = app;
            _token = token;
            _client = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(app.Urls.Single() + "/scim/"),
            };
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAndDisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<FileHttpHost> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
            var catalog = new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            ScimChallengeAuthentication.Register(builder.Services);
            builder.Logging.ClearProviders();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
            builder.Services.AddSingleton<IScimProvisioningAccessResolver>(new Access());
            builder.Services.AddScimTestChannels(catalog, Tenant);
            builder.Services.AddScimChannels(
                catalog,
                channels => channels.Add(
                    new ScimChannel(
                        FileChannel,
                        ScimChannelKind.File,
                        ScimTestChannels.All,
                        [],
                        [
                            ScimTestChannels.Full(ScimIdentityResourceTypes.User),
                            ScimTestChannels.Full(ScimIdentityResourceTypes.Group),
                        ])
                    {
                        TenantId = Tenant,
                    }));

            builder.Services.AddDbContext<FileHttpContext>(host.ConfigureFixture);
            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<FileHttpContext>();

            var app = builder.Build();
            app.Use(async (http, next) =>
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "fixture"));

                await next();
            });

            app
                .MapGroup("/scim")
                .MapScimIdentities(resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

            await app.StartAsync(cancellationToken);

            return new FileHttpHost(host, app, catalog, cancellationToken);
        }

        /// <summary>Runs the records as a complete file of the main file channel.</summary>
        internal Task<ScimSourceSyncReport> RunAsync(
            params ScimSourceRow[] rows
        ) => RunAsync(rows, []);

        /// <summary>
        ///     Runs the User and Group records as a complete file of the main file channel; a Group record names
        ///     its members by their personnel numbers.
        /// </summary>
        internal async Task<ScimSourceSyncReport> RunAsync(
            ScimSourceRow[] rows,
            ScimSourceRow[] groups
        )
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "file-job")], "job"));
            var host = new ScimFileRunHost(caller, scope.ServiceProvider, _catalog, _admission);
            var channel = new ScimFileChannel(
                FileChannel,
                new ScimFileResource(
                    new ScimImportMap(
                        ScimIdentityResourceTypes.User,
                        [
                            new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                            new ScimImportField(["name"], new ScimFilterPath(null, "displayName", null)),
                            new ScimImportField(
                                ["manager"],
                                new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "manager", "value")),
                        ]),
                    ["number"]),
                ScimSourceRemoval.Deactivate,
                new ScimFileResource(
                    new ScimImportMap(
                        ScimIdentityResourceTypes.Group,
                        [new ScimImportField(["name"], new ScimFilterPath(null, "displayName", null))]),
                    ["id"],
                    memberKeysField: ["members"]));

            return await channel.RunAsync(
                host,
                new ScimSourceSnapshot(rows, groups),
                ScimSourceSyncMode.Complete,
                _token);
        }

        internal async Task<Reply> CallAsync(
            HttpMethod method,
            string path,
            object? body = null,
            EntityTagHeaderValue? ifNoneMatch = null
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
            if (body is not null)
            {
                request.Content = new StringContent(
                    JsonSerializer.Serialize(body),
                    Encoding.UTF8,
                    "application/scim+json");
            }

            if (ifNoneMatch is not null)
            {
                request.Headers.IfNoneMatch.Add(ifNoneMatch);
            }

            using var response = await _client.SendAsync(request, _token);
            var bytes = await response.Content.ReadAsByteArrayAsync(_token);
            var row = bytes.Length == 0
                ? default
                : JsonSerializer.Deserialize<JsonElement>(bytes);

            return new Reply(response.StatusCode, row, response.Headers.ETag);
        }
    }

    private sealed class FileHttpContext : DbContext
    {
        public FileHttpContext(
            DbContextOptions<FileHttpContext> options
        ) : base(options) { }
    }

    /// <summary>Grants the SCIM client and the file job the inventory of the tenant with cursor pages.</summary>
    private sealed class Access : IScimProvisioningAccessResolver
    {
        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope("file-http", "source", "fixture"),
                new Uri(FileHttpHost.ServiceBase),
                _ => true,
                (_, _) => true,
                (_, _) => true,
                new ScimSearchGrant(null, "stable")));
    }
}
