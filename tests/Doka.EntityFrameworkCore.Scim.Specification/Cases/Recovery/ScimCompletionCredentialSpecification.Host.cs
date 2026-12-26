using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCompletionCredentialSpecification<TServer>
{
    /// <summary>
    /// A SCIM host that creates endpoint apps asynchronously; the owner may read the generated client token, the
    /// completion result is encrypted for the recipient, and a mapping and the journal observe every image.
    /// </summary>
    private sealed class QueuedEndpointApp : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ScimTestDatabase _database;
        private readonly AsyncServiceScope _lifetime;
        private readonly RSA _recipient = RSA.Create(2048);
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private string? _transactionId;

        private QueuedEndpointApp(
            ScimTestDatabase database
        )
        {
            _database = database;
            Signing = new ECDsaSecurityKey(_signer);
            Encryption = new ScimSetEncryption(new RsaSecurityKey(_recipient));
            var authority = new Authority(Signing, Encryption);
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            ScimChallengeAuthentication.Register(builder.Services);
            builder.Logging.ClearProviders();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
            builder.Services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
            builder.Services.AddSingleton<IScimDeviceCredentialDisclosure>(authority);
            builder.Services.AddSingleton<IScimAsyncAuthority>(authority);
            builder.Services.AddSingleton<IScimProvisioningAccessResolver>(authority);
            builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(authority);
            builder.Services.AddScimTestChannels(
                new ScimResourceCatalog([ScimDeviceResourceTypes.EndpointApp, ScimDeviceResourceTypes.Device]),
                "tenant");

            builder.Services.AddSingleton<ScimJournalPolicy>(Capture);
            builder.Services.AddSingleton<IScimResourceMapping<Host>>(Capture);
            builder.Services.AddScimProvider();
            builder.Services.AddSingleton(new ScimAsyncOptions { WorkerInterval = TimeSpan.FromMilliseconds(25) });

            builder.Services.AddDbContext<Host>(options => database.UseHost(options));
            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<Host>("Native_");

            _app = builder.Build();
            _app.Use(async (http, next) =>
            {
                http.User = Authority.Principal();
                await next();
            });

            var routes = _app.MapGroup("/scim");
            routes.MapScimIdentities(
                resourceTypes: [ScimDeviceResourceTypes.EndpointApp, ScimDeviceResourceTypes.Device]);

            routes.MapScimAsyncResults();
            _lifetime = _app.Services.CreateAsyncScope();
            Db = _lifetime.ServiceProvider.GetRequiredService<Host>();
            Results = _lifetime.ServiceProvider.GetRequiredService<IScimAsyncStore>();
            Resources = _lifetime.ServiceProvider.GetRequiredService<IScimResourceService>();
        }

        internal static ScimProvisioningScope Scope => Authority.Scope();

        private ECDsaSecurityKey Signing { get; }

        private ScimSetEncryption Encryption { get; }

        internal Capture Capture { get; } = new();

        internal Host Db { get; }

        internal IScimAsyncStore Results { get; }

        internal IScimResourceService Resources { get; }

        private HttpClient Client { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };

        internal string TransactionId => _transactionId
            ?? throw new InvalidOperationException("No creation was queued.");

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _lifetime.DisposeAsync();
            await _app.StopAndDisposeAsync();
            await _database.DisposeAsync();
            _signer.Dispose();
            _recipient.Dispose();
        }

        /// <summary>Opens the retained values of a journal entry with the host key ring.</summary>
        internal string OpenJournalValues(
            ScimJournalEntry entry
        ) => new ScimJournalProtection(_app.Services.GetRequiredService<IDataProtectionProvider>()).Open(
            entry.SchemaId,
            entry.TenantId,
            entry.SourceId,
            entry.ResourceId,
            entry.Revision,
            ScimJournalProtection.Values,
            entry.ReleasedValues ?? throw new InvalidOperationException("The entry retains no values."));

        internal static async Task<QueuedEndpointApp> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken
        )
        {
            var host = new QueuedEndpointApp(await server.CreateAsync(databaseLevel, efLevel, cancellationToken));
            await host
                .Db
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(cancellationToken);

            await host._app.StartAsync(cancellationToken);
            host.Client.BaseAddress = new Uri(host._app.Urls.Single() + "/scim/");

            return host;
        }

        /// <summary>Posts the creation of the endpoint app Original with an asynchronous response.</summary>
        internal Task<HttpResponseMessage> QueueAsync(
            CancellationToken cancellationToken
        ) => QueueAsync(
            "EndpointApps",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
                    applicationType = "deviceControl",
                    applicationName = "Original",
                }),
            cancellationToken);

        /// <summary>Posts the creation of a resource with an asynchronous response.</summary>
        internal async Task<HttpResponseMessage> QueueAsync(
            string endpoint,
            string body,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            request.Headers.Add("Prefer", "respond-async");
            var queued = await Client.SendAsync(request, cancellationToken);
            _transactionId = queued.Headers.TryGetValues("Set-Txn", out var values)
                ? values.Single()
                : null;

            return queued;
        }

        /// <summary>Waits until the worker has completed the queued creation and returns its stored result.</summary>
        internal async Task<ScimAsyncRecord> AwaitCompletionAsync(
            CancellationToken cancellationToken
        )
        {
            // WHY: The worker runs on its own 25 ms schedule; the loop only waits for its completion.
            while (true)
            {
                var record = await Results.FindResultAsync(TransactionId, Scope, cancellationToken);
                if (record?.Completed is not null)
                {
                    return record;
                }

                await Task.Delay(25, cancellationToken);
            }
        }

        internal async Task ArrangeCompletedAsync(
            CancellationToken cancellationToken
        )
        {
            using var queued = await QueueAsync(cancellationToken);
            await ScimAsyncAnswers.AcceptedTransactionAsync(queued, cancellationToken);
            await AwaitCompletionAsync(cancellationToken);
        }

        /// <summary>Fetches the completion result and returns its encrypted token and the decrypted response.</summary>
        internal async Task<Completion> FetchCompletionAsync(
            CancellationToken cancellationToken
        )
        {
            using var response = await Client.GetAsync(
                new Uri("AsyncResults/" + TransactionId, UriKind.Relative),
                cancellationToken);

            var jwe = await ScimAsyncAnswers.CompletionTokenAsync(response, cancellationToken);
            var verified = Encryption.Verify(jwe, "issuer", "recipient", Signing);

            return new Completion(
                response.StatusCode,
                jwe,
                verified
                    .GetProperty("events")
                    .GetProperty(ScimEventUris.AsyncResponse)
                    .GetProperty("response")
                    .Clone());
        }

        /// <summary>Completes the creation, fetches the result and returns it.</summary>
        internal async Task<Completion> ArrangeFetchedAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeCompletedAsync(cancellationToken);
            return await FetchCompletionAsync(cancellationToken);
        }
    }

    /// <summary>The status, the encrypted token and the decrypted response of one fetched completion result.</summary>
    private sealed record Completion(
        HttpStatusCode Status,
        string Jwe,
        JsonElement Response
    )
    {
        internal string Id => Response
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The completion response has no id.");

        internal string Secret => Response
                .GetProperty("clientToken")
                .GetString()
            ?? throw new InvalidOperationException("The completion response has no client token.");
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    private sealed class Capture : ScimJournalPolicy, IScimResourceMapping<Host>
    {
        internal ConcurrentQueue<JsonElement> Images { get; } = new();

        public Task StageAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            if (change.Before is not null)
            {
                Images.Enqueue(change.Before.Resource.Clone());
            }

            if (change.After is not null)
            {
                Images.Enqueue(change.After.Resource.Clone());
            }

            return Task.CompletedTask;
        }

        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => true;
    }

    private sealed class Authority : IScimAsyncAuthority, IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver,
        IScimDeviceCredentialDisclosure
    {
        private readonly ScimSetEncryption _encryption;
        private readonly SecurityKey _key;

        public Authority(
            SecurityKey key,
            ScimSetEncryption encryption
        )
        {
            _key = key;
            _encryption = encryption;
        }

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope scope,
            CancellationToken cancellationToken
        ) => Task.FromResult<ClaimsPrincipal?>(Principal());

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimProvisioningScope?>(Scope());

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAsyncGrant?>(
            new ScimAsyncGrant(
                Scope(),
                resourceType == ScimDeviceResourceTypes.Device.Name
                    ? ScimDeviceResourceTypes.Device
                    : ScimDeviceResourceTypes.EndpointApp,
                "one",
                "issuer",
                "recipient",
                new SigningCredentials(_key, SecurityAlgorithms.EcdsaSha256),
                _encryption)
            {
                Credentials = new ScimCompletionCredentials(
                    "one",
                    field => field.Caller.Identity?.Name == "owner"
                        && field.Method == "POST"
                        && CanRead(field.Grant.Scope, field.SubjectId, field.SchemaId, field.Attribute)),
            });

        public string GetRevision(
            ScimProvisioningScope scope
        ) => "one";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => scope.ActorId == "owner" && schemaId == ScimDeviceSchemas.EndpointApp.Id && attribute == "clientToken";

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "tenant",
                "idp",
                ScimCompletionCredentialValues.Authority.Base,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimDeviceResourceTypes.EndpointApp, ScimDeviceResourceTypes.Device]));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                Scope(),
                ScimCompletionCredentialValues.Authority.Base,
                _ => true,
                (_, _) => true,
                (_, _) => true));

        internal static ClaimsPrincipal Principal()
            => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner")], "fixture"));

        internal static ScimProvisioningScope Scope() => new(
            "tenant",
            "idp",
            "owner",
            serviceBase: ScimCompletionCredentialValues.Authority.Base);
    }
}
