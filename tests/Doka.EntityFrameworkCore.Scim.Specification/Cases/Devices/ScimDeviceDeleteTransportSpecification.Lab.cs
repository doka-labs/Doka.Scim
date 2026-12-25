using System.Data;
using System.Net.Http.Headers;
using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Delivery;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceDeleteTransportSpecification<TServer>
{
    /// <summary>The outcome of a deletion over one transport.</summary>
    private sealed record Deletion(
        HttpStatusCode? Status,
        string? OperationStatus,
        string? Txn,
        HttpStatusCode? ResultStatus,
        JsonElement? Completion
    );

    /// <summary>
    /// An HTTP host whose device deletes withdraw the network contribution of the deleting source: locally, inside a
    /// shared transaction, or through a network backend, and for a sensor collection through the backend.
    /// </summary>
    private sealed class DeleteLab : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly CancellationToken _cancellationToken;
        private readonly ScimAdapterHost _host;
        private readonly ECDsa _key;

        private DeleteLab(
            ScimAdapterHost host,
            ECDsa key,
            WebApplication app,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _key = key;
            _app = app;
            _cancellationToken = cancellationToken;
            Client = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(app.Urls.Single() + "/scim/"),
            };

            Key = new ECDsaSecurityKey(key);
        }

        internal HttpClient Client { get; }

        private SecurityKey Key { get; }

        private IServiceProvider Services => _app.Services;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAndDisposeAsync();
            _key.Dispose();
            await _host.DisposeAsync();
        }

        internal static Task<DeleteLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        ) => StartAsync(database, null, cancellationToken);

        /// <summary>Starts a lab whose requests can stall in the database under short operation budgets.</summary>
        internal static async Task<DeleteLab> StartAsync(
            ScimTestDatabase database,
            ScimRequestStall? stall,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
            var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var authority = new Authority(new ECDsaSecurityKey(key));
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            ScimChallengeAuthentication.Register(builder.Services);
            builder.Logging.ClearProviders();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            Register(builder.Services, host, authority, stall);
            var app = builder.Build();
            if (stall is not null)
            {
                app.Use(stall.ObserveAsync);
            }

            app.Use(async (http, next) =>
            {
                var credential = http.Request.Headers.Authorization.ToString();
                var actor = ScimDeviceDeleteTransportValues.Modes.FirstOrDefault(mode
                    => credential == "Bearer fixture-" + mode);

                if (actor is null)
                {
                    http.Response.StatusCode = 401;
                    return;
                }

                http.User = Authority.Principal(actor);
                await next();
            });

            var routes = app.MapGroup("/scim");
            routes.MapScimIdentities(
                resourceTypes: [ScimDeviceResourceTypes.Device, ScimDeviceDeleteTransportValues.Sensor]);

            routes.MapScimBulk();
            routes.MapScimAsyncResults();
            await app.StartAsync(cancellationToken);

            return new DeleteLab(host, key, app, cancellationToken);
        }

        private static ScimProvisioningScope Scope(
            string mode
        ) => new("device-qualification", mode, mode);

        internal void UseCredential(
            string mode
        ) => Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "fixture-" + mode);

        /// <summary>Creates a device in the source of the mode with contributions of three owners.</summary>
        internal async Task<string> CreateDeviceAsync(
            string mode
        )
        {
            await using var di = Services.CreateAsyncScope();
            var type = ScimDeviceResourceTypes.Device;
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        active = true,
                    }),
                type);

            var created = await di
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(Scope(mode), type, input, _cancellationToken);

            var id = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The device has no id.");

            await AddBindingsAsync(id, 3, mode, "other-source", "manual");

            return id;
        }

        internal async Task AddBindingsAsync(
            string device,
            long generation,
            params string[] owners
        )
        {
            await using var di = Services.CreateAsyncScope();
            var db = di.ServiceProvider.GetRequiredService<ScimAdapterContext>();
            foreach (var owner in owners)
            {
                db.Add(
                    new ScimDeviceBinding
                    {
                        Key = Guid.NewGuid(),
                        Owner = owner,
                        Device = device,
                        Generation = generation,
                    });
            }

            await db.SaveChangesAsync(_cancellationToken);
        }

        /// <summary>Deletes the device over the transport and reports what the transport answered.</summary>
        internal Task<Deletion> DeleteAsync(
            string mode,
            string transport,
            string id
        ) => new Dictionary<string, Func<Task<Deletion>>>(StringComparer.Ordinal)
        {
            ["service"] = () => DeleteThroughTheServiceAsync(mode, id),
            ["http"] = () => DeleteOverHttpAsync(id),
            ["bulk"] = () => DeleteInABulkAsync(id),
            ["async"] = () => DeleteAsynchronouslyAsync(mode, id),
        }[transport]();

        /// <summary>Dispatches the delivery targets until no message waits for or holds a delivery attempt.</summary>
        /// <remarks>
        /// The lab is the only dispatcher of the host. A pass can leave a message open for a later pass, so the lab
        /// repeats until the stored state shows no open message.
        /// </remarks>
        internal async Task SettleDeliveriesAsync()
        {
            while (true)
            {
                await using var di = Services.CreateAsyncScope();
                foreach (var registration in di.ServiceProvider.GetServices<IScimDeliveryRegistration>())
                {
                    try
                    {
                        await registration
                            .Resolve(di.ServiceProvider)
                            .DispatchAsync(_cancellationToken);
                    }
                    catch (ScimProtocolException error) when (error.Status == 503)
                    {
                        // WHY: A pass that finds the inventory busy rolls back as the worker's own pass would; the
                        // stored state decides below whether to repeat.
                    }
                }

                var open = await di
                    .ServiceProvider
                    .GetRequiredService<ScimAdapterContext>()
                    .Set<ScimDeliveryMessage>()
                    .AsNoTracking()
                    .AnyAsync(
                        row => row.State == ScimDeliveryState.Pending || row.State == ScimDeliveryState.Claimed,
                        _cancellationToken);

                if (!open)
                {
                    return;
                }

                // WHY: The pause only spaces the passes over an open message and bounds nothing.
                await Task.Delay(TimeSpan.FromMilliseconds(50), _cancellationToken);
            }
        }

        internal async Task<ScimDeliveryState[]> ReadDeliveryStatesAsync()
        {
            await using var di = Services.CreateAsyncScope();

            return await di
                .ServiceProvider
                .GetRequiredService<ScimAdapterContext>()
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .Select(row => row.State)
                .ToArrayAsync(_cancellationToken);
        }

        internal async Task<string[]> ReadOwnersAsync(
            string device
        )
        {
            await using var di = Services.CreateAsyncScope();

            return await di
                .ServiceProvider
                .GetRequiredService<ScimAdapterContext>()
                .Set<ScimDeviceBinding>()
                .AsNoTracking()
                .Where(row => row.Device == device)
                .OrderBy(row => row.Owner)
                .Select(row => row.Owner)
                .ToArrayAsync(_cancellationToken);
        }

        internal async Task<List<ScimDeviceReceipt>> ReadReceiptsAsync(
            string device
        )
        {
            await using var di = Services.CreateAsyncScope();

            return await di
                .ServiceProvider
                .GetRequiredService<ScimAdapterContext>()
                .Set<ScimDeviceReceipt>()
                .AsNoTracking()
                .Where(row => row.Device == device)
                .ToListAsync(_cancellationToken);
        }

        internal async Task<ScimJournalPage> ReadJournalAsync(
            string mode,
            string id
        )
        {
            await using var di = Services.CreateAsyncScope();

            return await di
                .ServiceProvider
                .GetRequiredService<IScimJournal>()
                .ReadAsync(
                    Scope(mode),
                    ScimDeviceResourceTypes.Device.Name,
                    id,
                    0,
                    5,
                    null,
                    null,
                    _cancellationToken);
        }

        private static void Register(
            IServiceCollection services,
            ScimAdapterHost host,
            Authority authority,
            ScimRequestStall? stall
        )
        {
            services.AddDbContext<ScimAdapterContext>(builder =>
            {
                host.ConfigureFixture(builder);
                if (stall is not null)
                {
                    builder.AddInterceptors(stall.Interceptors);
                }
            });

            if (stall is not null)
            {
                services.AddSingleton(stall.Budget);
            }

            services.AddDbContext<Secondary>(host.ConfigureFixture);
            services
                .AddScimTestTransport()
                .AddScimResourceStore<ScimAdapterContext>();

            services.AddSingleton<IScimAsyncAuthority>(authority);
            services.AddSingleton<IScimProvisioningAccessResolver>(authority);
            services.AddSingleton<IScimDiscoveryAccessResolver>(authority);
            services.AddScimTestChannels(
                new ScimResourceCatalog([ScimDeviceResourceTypes.Device, ScimDeviceDeleteTransportValues.Sensor]),
                "device-qualification");

            services.AddSingleton<ScimJournalPolicy, Audit>();
            services.AddScimProvider();
            services.AddSingleton(new ScimAsyncOptions { WorkerInterval = TimeSpan.FromMilliseconds(50) });

            // WHY: The tests decide when the delete targets dispatch; the provider's delivery worker would withdraw
            // a backend contribution on its own tick before a test reads the contributions it expects to remain.
            services.AddSingleton(new ScimDeliveryWorkerOptions { Enabled = false });
            services.AddScimDeviceDeletePolicy<ScimAdapterContext, Policy>(Target("local"));
            services.AddScimSharedDeviceDeletePolicy<ScimAdapterContext, Secondary, Policy>(
                Target("shared"),
                (_, connection, builder) =>
                {
                    host.ConfigureFixture(builder);
                    var relational = RelationalOptionsExtension.Extract(builder.Options);
                    ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
                        relational.WithConnection(connection, false));
                });

            services.AddScimDeviceDeletePolicy<ScimAdapterContext, Policy>(Target("backend"));
            services.AddKeyedScoped<IScimDeviceNetworkBackend, Backend>(Target("backend"));
            var sensors = ScimDeviceDeleteTarget.ForCollection(
                ScimDeviceDeleteTransportValues.Sensor,
                "device-qualification",
                "backend",
                "access-service",
                "gateway",
                "contribution",
                1);

            services.AddScimDeviceDeletePolicy<ScimAdapterContext, Policy>(sensors);
            services.AddKeyedScoped<IScimDeviceNetworkBackend, Backend>(sensors);
        }

        private static ScimDeviceDeleteTarget Target(
            string source
        ) => new("device-qualification", source, "access-service", "gateway", "contribution", 1);

        private async Task<Deletion> DeleteThroughTheServiceAsync(
            string mode,
            string id
        )
        {
            await using var di = Services.CreateAsyncScope();
            await di
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .DeleteAsync(Scope(mode), ScimDeviceResourceTypes.Device, id, null, _cancellationToken);

            return new Deletion(null, null, null, null, null);
        }

        private async Task<Deletion> DeleteOverHttpAsync(
            string id
        )
        {
            using var response = await Client.DeleteAsync(
                new Uri("Devices/" + id, UriKind.Relative),
                _cancellationToken);

            return new Deletion(response.StatusCode, null, null, null, null);
        }

        private async Task<Deletion> DeleteInABulkAsync(
            string id
        )
        {
            using var request = new StringContent(
                JsonSerializer.Serialize(
                    new
                    {
                        schemas = ScimDeviceDeleteTransportValues.Bulk,
                        Operations = new[]
                        {
                            new
                            {
                                method = "DELETE",
                                path = "/Devices/" + id,
                            },
                        },
                    }),
                Encoding.UTF8,
                "application/scim+json");

            using var response = await Client.PostAsync(new Uri("Bulk", UriKind.Relative), request, _cancellationToken);
            using var body = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(_cancellationToken),
                cancellationToken: _cancellationToken);

            var operation = body
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString();

            return new Deletion(response.StatusCode, operation, null, null, null);
        }

        /// <summary>Requests the deletion of the device with <c>respond-async</c> and returns the answer.</summary>
        internal async Task<HttpResponseMessage> QueueDeletionAsync(
            string id
        )
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri("Devices/" + id, UriKind.Relative));
            request.Headers.Add("Prefer", "respond-async");

            return await Client.SendAsync(request, _cancellationToken);
        }

        /// <summary>Deletes with <c>respond-async</c> and polls the result until it is no longer pending.</summary>
        private async Task<Deletion> DeleteAsynchronouslyAsync(
            string mode,
            string id
        )
        {
            using var response = await QueueDeletionAsync(id);
            var txn = await ScimAsyncAnswers.AcceptedTransactionAsync(response, _cancellationToken);
            var status = await Client.GetAsync(new Uri("AsyncResults/" + txn, UriKind.Relative), _cancellationToken);
            while (status.StatusCode == HttpStatusCode.Accepted)
            {
                status.Dispose();
                await Task.Delay(20, _cancellationToken);
                status = await Client.GetAsync(new Uri("AsyncResults/" + txn, UriKind.Relative), _cancellationToken);
            }

            using (status)
            {
                var result = ScimSetCodec.Verify(
                    await ScimAsyncAnswers.CompletionTokenAsync(status, _cancellationToken),
                    "issuer",
                    mode,
                    Key);

                return new Deletion(response.StatusCode, null, txn, status.StatusCode, result);
            }
        }
    }

    private sealed class Secondary : DbContext
    {
        public Secondary(
            DbContextOptions<Secondary> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ScimDeviceDeleteModel.ConfigureModel(modelBuilder);
    }

    private sealed class Audit : ScimJournalPolicy
    {
        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => scope.TenantId == "device-qualification" && scope.ActorId == scope.SourceId && resourceType == "Device";

        public override bool ReadMappings(
            ScimProvisioningScope scope,
            string resourceType,
            string resourceId
        ) => scope.ActorId == scope.SourceId;
    }

    // WHY: The service container creates the policy.
    [UsedImplicitly]
    private sealed class Policy : IScimDeviceDeletePolicy<DbContext>
    {
        public async Task<ScimDeviceDeleteAssessment?> StageAsync(
            DbContext db,
            ScimDeviceDeleteIntent intent,
            CancellationToken cancellationToken
        )
        {
            var owned = await db
                .Set<ScimDeviceBinding>()
                .SingleAsync(
                    row => row.Device == intent.DeviceId && row.Owner == intent.Target.Source,
                    cancellationToken);

            var external = intent.Target.Source == "backend";
            if (!external)
            {
                db.Remove(owned);
            }

            var proof = Guid.NewGuid();
            db.Add(
                new ScimDeviceReceipt
                {
                    Id = proof,
                    Operation = intent.OperationId,
                    Device = intent.DeviceId,
                    ResourceType = intent.Target.ResourceType,
                    ResourceEndpoint = intent.Target.ResourceEndpoint,
                    SchemaId = intent.Target.SchemaId,
                });

            return new ScimDeviceDeleteAssessment(
                intent,
                external
                    ? ScimDeviceDeleteDisposition.RequiresBackend
                    : ScimDeviceDeleteDisposition.WithdrawnLocally,
                owned.Key,
                owned.Generation,
                proof);
        }
    }

    private sealed class Backend : IScimDeviceNetworkBackend
    {
        private readonly Secondary _db;

        public Backend(
            Secondary db
        )
        {
            _db = db;
        }

        public bool CanRepeatUnknown => true;

        public Task<bool> IsCurrentAsync(
            ScimDeviceWithdrawal job,
            CancellationToken cancellationToken
        ) => _db
            .Set<ScimDeviceReceipt>()
            .AnyAsync(
                row => row.Id == job.PolicyEvidence && row.Operation == job.Operation.OperationId,
                cancellationToken);

        public async Task<ScimDeviceWithdrawalProof?> WithdrawAsync(
            ScimDeviceWithdrawal job,
            CancellationToken cancellationToken
        )
        {
            await using var tx = await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

            var known = await _db
                .Set<ScimDeviceReceipt>()
                .AsNoTracking()
                .SingleOrDefaultAsync(row => row.Operation == job.Operation.MessageId, cancellationToken);

            if (known is not null)
            {
                return new ScimDeviceWithdrawalProof(job, known.Id);
            }

            if (!await IsCurrentAsync(job, cancellationToken))
            {
                return null;
            }

            var matches = await _db
                .Set<ScimDeviceBinding>()
                .Where(row => row.Key == job.BindingId
                    && row.Generation == job.BindingRevision
                    && row.Device == job.Operation.ResourceId
                    && row.Owner == job.Operation.Source)
                .ExecuteDeleteAsync(cancellationToken);

            if (matches != 1)
            {
                return null;
            }

            var proof = Guid.NewGuid();
            _db.Add(
                new ScimDeviceReceipt
                {
                    Id = proof,
                    Operation = job.Operation.MessageId,
                    ResourceType = job.Operation.ResourceType,
                    Device = job.Operation.ResourceId,
                    ResourceEndpoint = job.ResourceEndpoint,
                    SchemaId = job.SchemaId,
                });

            await _db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return new ScimDeviceWithdrawalProof(job, proof);
        }
    }

    private sealed class Authority : IScimAsyncAuthority, IScimDiscoveryAccessResolver, IScimProvisioningAccessResolver
    {
        private readonly SecurityKey _key;

        public Authority(
            SecurityKey key
        )
        {
            _key = key;
        }

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimProvisioningScope?>(Scope(caller));

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        ) => Task.FromResult<ClaimsPrincipal?>(Principal(original.ActorId));

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAsyncGrant?>(
            new ScimAsyncGrant(
                Scope(caller),
                ScimDeviceResourceTypes.Device,
                "revision",
                "issuer",
                Scope(caller)
                    .SourceId,
                new SigningCredentials(_key, SecurityAlgorithms.EcdsaSha256)));

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "device-qualification",
                Scope(caller)
                    .SourceId,
                ScimDeviceDeleteTransportValues.Authority.Base,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimDeviceResourceTypes.Device]));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? id,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                Scope(caller),
                ScimDeviceDeleteTransportValues.Authority.Base,
                _ => true,
                (_, _) => true,
                (_, _) => true));

        internal static ClaimsPrincipal Principal(
            string actor
        ) => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, actor), .. ScimTestTokens.Valid()], "fixture"));

        private static ScimProvisioningScope Scope(
            ClaimsPrincipal caller
        )
        {
            var actor = caller.Identity?.Name
                ?? throw new InvalidOperationException("The fixture expected an authenticated actor.");

            return new ScimProvisioningScope("device-qualification", actor, actor);
        }
    }
}
