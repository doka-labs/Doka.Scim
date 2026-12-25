using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Events;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceGrantSpecification<TServer>
{
    /// <summary>
    /// Starts a SCIM host on the database with a worker that waits for release, creates two devices that the owner
    /// delegates to the peer for read and patch, and reads the first device page as the peer.
    /// </summary>
    private async Task<GrantHost> StartGrantHostAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken,
        ScimResourceTypeDefinition? type = null
    )
    {
        type ??= ScimDeviceResourceTypes.Device;
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        ScimChallengeAuthentication.Register(builder.Services);
        builder.Logging.ClearProviders();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var authority = new Authority(new ECDsaSecurityKey(ecdsa), type);
        builder.Services.AddSingleton<IScimAsyncAuthority>(authority);
        builder.Services.AddScimProvider();
        builder.Services.AddSingleton(new ScimAsyncOptions { WorkerInterval = TimeSpan.FromMilliseconds(20) });

        builder.Services.AddSingleton<IScimDeviceGrantAuthority>(authority);
        builder.Services.AddSingleton<IScimDeviceCreatorLifecycleAuthority>(authority);
        builder.Services.AddSingleton<IScimProvisioningAccessResolver>(authority);
        builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(authority);
        builder.Services.AddScimTestChannels(new ScimResourceCatalog([type]), "tenant");
        builder.Services.AddSingleton<IScimPublicationSubscriptions>(authority);
        if (type.Name == ScimDeviceResourceTypes.EndpointApp.Name)
        {
            AddEnrollment(builder.Services);
        }

        builder.Services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());

        // WHY: The options callback runs only while the provider built from these services is alive, and the host
        // disposes that provider before the database.
        builder.Services.AddDbContext<Host>(options => database.UseHost(options));
        builder
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<Host>("Grant_");

        var app = builder.Build();
        app.Use(async (http, next) =>
        {
            var actor = http
                    .Request
                    .Headers["X-Actor"]
                    .FirstOrDefault()
                ?? "peer";

            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, actor)], "fixture"));
            await next();
        });

        var routes = app.MapGroup("/scim");
        routes.MapScimIdentities(resourceTypes: [type]);
        routes.MapScimBulk();
        routes.MapScimAsyncResults();
        var host = new GrantHost(database, ecdsa, authority, app);
        await host
            .Db
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        await host.CreateDelegatedDevicesAsync(cancellationToken);
        await app.StartAsync(cancellationToken);
        host.Client.BaseAddress = new Uri(app.Urls.Single() + "/scim/");
        var first = await host.ReadAsync(host.Collection + "?count=1", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, first.Status);
        host.Cursor = first
                .Body
                .GetProperty("nextCursor")
                .GetString()
            ?? string.Empty;

        return host;
    }

    private static void AddEnrollment(
        IServiceCollection services
    )
    {
        var enrollment = new ScimDeviceStorageLab.Enrollment();
        services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        services.AddSingleton<IScimDeviceCredentialDisclosure>(enrollment);
        services.AddSingleton<IScimEndpointEnrollmentAuthority>(enrollment);
        services.AddSingleton<IScimEndpointAuthenticationPolicy, ScimEndpointEnrollmentPolicy>();
    }

    private async Task<GrantHost> RetireCreatorAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken,
        ScimResourceTypeDefinition? type = null
    )
    {
        var host = await StartGrantHostAsync(databaseLevel, efLevel, cancellationToken, type);
        await host.QueuePatchesAsync(cancellationToken);
        await host.ApplyRetirementTwiceAsync(cancellationToken);

        return host;
    }

    private async Task<GrantHost> CompleteQueuedPatchesAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var host = await RetireCreatorAsync(databaseLevel, efLevel, cancellationToken);
        host.Authority.ReleaseWorker.SetResult();
        RequireOutcome(
            HttpStatusCode.OK,
            (await host.WaitForResultAsync("AsyncResults/" + host.PendingOne, cancellationToken)).Status);

        RequireOutcome(
            HttpStatusCode.OK,
            (await host.WaitForResultAsync("AsyncResults/" + host.PendingBulk + "/0", cancellationToken)).Status);

        return host;
    }

    /// <summary>
    /// Withdraws the peer grant on the first device and prepares a corrected, non-permanent creator decision.
    /// </summary>
    private async Task<GrantHost> WithdrawFirstGrantAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var host = await CompleteQueuedPatchesAsync(databaseLevel, efLevel, cancellationToken);
        using var bulk = new StringContent(host.BulkBody, Encoding.UTF8, "application/scim+json");
        using var response = await host.Client.PostAsync(new Uri("Bulk", UriKind.Relative), bulk, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, response.StatusCode);
        await host.Grants.ChangeAsync(
            ScimDeviceGrantValues.Owner,
            ScimDeviceResourceTypes.Device,
            host.Ids[0],
            ScimDeviceGrantValues.Peer.ActorId,
            ScimDeviceDelegatedOperations.None,
            false,
            4,
            "withdrawn",
            "v5",
            cancellationToken);

        host.CorrectedDecision = ScimDeviceGrantValues.Retirement with
        {
            ExpectedRevision = 4,
            Revision = 8,
            Evidence = "corrected",
            PermanentlyRetired = false,
        };

        host.Authority.Verified = host.CorrectedDecision;

        return host;
    }

    private sealed record GrantReply(
        HttpStatusCode Status,
        JsonElement Body
    );

    private sealed record GrantResult(
        HttpStatusCode Status,
        string Body
    );

    /// <summary>
    /// Database, SCIM host, peer client and setup scope of one device-grant case, disposed in reverse order.
    /// </summary>
    private sealed class GrantHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ScimTestDatabase _database;
        private readonly ECDsa _ecdsa;
        private readonly AsyncServiceScope _setup;

        internal GrantHost(
            ScimTestDatabase database,
            ECDsa ecdsa,
            Authority authority,
            WebApplication app
        )
        {
            _database = database;
            _ecdsa = ecdsa;
            Authority = authority;
            _app = app;
            _setup = app.Services.CreateAsyncScope();

            // WHY: The client serves this case only and ends with its one in-process server, so no pooled handler is
            // reused.
            // ReSharper disable once ShortLivedHttpClient
            Client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        }

        internal Authority Authority { get; }

        internal HttpClient Client { get; }

        internal Host Db => _setup.ServiceProvider.GetRequiredService<Host>();

        internal ScimDeviceAdministration<Host> Grants
            => _setup.ServiceProvider.GetRequiredService<ScimDeviceAdministration<Host>>();

        internal List<string> Ids { get; } = [];

        private ScimResourceTypeDefinition Type => Authority.Type;

        internal string Collection => Type.Endpoint.TrimStart('/');

        /// <summary>A patch that changes one field of the resource type.</summary>
        private string Patch => Type.Name == ScimDeviceResourceTypes.Device.Name
            ? DeactivatePatch
            : RenamePatch;

        internal string Cursor { get; set; } = string.Empty;

        internal ScimDeviceCreatorDecision CorrectedDecision { get; set; } = ScimDeviceGrantValues.Retirement;

        internal string PendingOne { get; private set; } = string.Empty;

        internal string PendingBulk { get; private set; } = string.Empty;

        internal string BulkBody => JsonSerializer.Serialize(
            new
            {
                schemas = ScimDeviceGrantValues.Shared.Bulk,
                Operations = new[]
                {
                    new
                    {
                        method = "PATCH",
                        path = Type.Endpoint + "/" + Ids[0],
                        data = JsonSerializer.Deserialize<JsonElement>(Patch),
                    },
                },
            });

        public async ValueTask DisposeAsync()
        {
            Authority.ReleaseWorker.TrySetResult();
            Client.Dispose();
            await _setup.DisposeAsync();
            await _app.StopAndDisposeAsync();
            _ecdsa.Dispose();
            await _database.DisposeAsync();
        }

        internal async Task CreateDelegatedDevicesAsync(
            CancellationToken cancellationToken
        )
        {
            var type = Type;
            var store = _setup.ServiceProvider.GetRequiredService<IScimResourceService>();
            var data = ScimResourceInputValidator.Parse(
                type.Name == ScimDeviceResourceTypes.Device.Name
                    ? JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { type.BaseSchema.Id },
                            active = true,
                        })
                    : JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { type.BaseSchema.Id },
                            applicationName = "collector",
                            applicationType = "telemetry",
                        }),
                type);

            long revision = 0;
            for (var index = 0; index < 2; index++)
            {
                var id = (await store.CreateAsync(ScimDeviceGrantValues.Owner, type, data, cancellationToken))
                    .Resource
                    .GetProperty("id")
                    .GetString()
                    ?? throw new InvalidOperationException("The device has no id.");

                Ids.Add(id);
                revision = await Grants.ChangeAsync(
                    ScimDeviceGrantValues.Owner,
                    type,
                    id,
                    "peer",
                    ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Patch,
                    false,
                    revision,
                    "ticket",
                    "v1",
                    cancellationToken);
            }
        }

        /// <summary>Pauses or resumes the read grant of the peer on the first resource.</summary>
        internal Task<long> ChangeGrantAsync(
            long revision,
            bool paused,
            CancellationToken cancellationToken
        ) => Grants.ChangeAsync(
            ScimDeviceGrantValues.Owner,
            Type,
            Ids[0],
            ScimDeviceGrantValues.Peer.ActorId,
            ScimDeviceDelegatedOperations.Read,
            paused,
            revision,
            "ticket",
            "v1",
            cancellationToken);

        internal async Task<GrantReply> ReadAsync(
            string path,
            CancellationToken cancellationToken
        ) => await SendAsAsync("peer", HttpMethod.Get, path, null, cancellationToken);

        internal async Task<GrantReply> SendAsAsync(
            string actor,
            HttpMethod method,
            string path,
            string? body,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
            request.Headers.Add("X-Actor", actor);
            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            }

            using var reply = await Client.SendAsync(request, cancellationToken);

            return new GrantReply(
                reply.StatusCode,
                JsonSerializer.Deserialize<JsonElement>(await reply.Content.ReadAsByteArrayAsync(cancellationToken)));
        }

        /// <summary>
        /// Queues the deactivating patch of the first device, directly and as a bulk, and waits for the held worker.
        /// </summary>
        internal async Task QueuePatchesAsync(
            CancellationToken cancellationToken
        )
        {
            PendingOne = await SubmitAsync(HttpMethod.Patch, Collection + "/" + Ids[0], Patch, cancellationToken);
            PendingBulk = await SubmitAsync(HttpMethod.Post, "Bulk", BulkBody, cancellationToken);
            await Authority.WorkerWaiting.Task.WaitAsync(cancellationToken);
        }

        /// <summary>Applies the verified retirement on two connections that start together.</summary>
        internal async Task ApplyRetirementTwiceAsync(
            CancellationToken cancellationToken
        )
        {
            Authority.Verified = ScimDeviceGrantValues.Retirement;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = ApplyRetirementAsync(gate.Task, cancellationToken);
            var second = ApplyRetirementAsync(gate.Task, cancellationToken);
            gate.SetResult();
            await Task.WhenAll(first, second);
        }

        /// <summary>Polls the result until it is no longer pending.</summary>
        internal async Task<GrantResult> WaitForResultAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            while (true)
            {
                using var results = await Client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);
                if (results.StatusCode != HttpStatusCode.Accepted)
                {
                    return new GrantResult(
                        results.StatusCode,
                        await results.Content.ReadAsStringAsync(cancellationToken));
                }

                await Task.Delay(20, cancellationToken);
            }
        }

        private async Task ApplyRetirementAsync(
            Task gate,
            CancellationToken cancellationToken
        )
        {
            await using var lifetime = _app.Services.CreateAsyncScope();
            await gate.WaitAsync(cancellationToken);
            await lifetime
                .ServiceProvider
                .GetRequiredService<ScimDeviceAdministration<Host>>()
                .ReconcileCreatorAsync(
                    ScimDeviceGrantValues.Admin,
                    ScimDeviceGrantValues.Retirement,
                    cancellationToken);
        }

        private async Task<string> SubmitAsync(
            HttpMethod method,
            string path,
            string body,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            request.Headers.Add("Prefer", "respond-async");
            using var queued = await Client.SendAsync(request, cancellationToken);

            return await ScimAsyncAnswers.AcceptedTransactionAsync(queued, cancellationToken);
        }
    }
}
