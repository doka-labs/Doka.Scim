using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.Scim.Protocol.Async;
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
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var builder = WebApplication.CreateBuilder();
        ScimChallengeAuthentication.Register(builder.Services);
        builder.Logging.ClearProviders();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var authority = new Authority(new ECDsaSecurityKey(ecdsa));
        builder.Services.AddSingleton<IScimAsyncAuthority>(authority);
        builder.Services.AddScimProvider();
        builder.Services.AddSingleton(new ScimAsyncOptions { WorkerInterval = TimeSpan.FromMilliseconds(20) });

        builder.Services.AddSingleton<IScimDeviceGrantAuthority>(authority);
        builder.Services.AddSingleton<IScimDeviceCreatorLifecycleAuthority>(authority);
        builder.Services.AddSingleton<IScimProvisioningAccessResolver>(authority);
        builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(authority);
        builder.Services.AddScimTestChannels(new ScimResourceCatalog([ScimDeviceResourceTypes.Device]), "tenant");
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());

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
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "peer")], "fixture"));
            await next();
        });

        var routes = app.MapGroup("/scim");
        routes.MapScimIdentities(resourceTypes: [ScimDeviceResourceTypes.Device]);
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
        var first = await host.ReadAsync("Devices?count=1&attributes=id,active", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, first.Status);
        host.Cursor = first
                .Body
                .GetProperty("nextCursor")
                .GetString()
            ?? string.Empty;

        return host;
    }

    private async Task<GrantHost> RetireCreatorAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var host = await StartGrantHostAsync(databaseLevel, efLevel, cancellationToken);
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
            Client = new HttpClient();
        }

        internal Authority Authority { get; }

        internal HttpClient Client { get; }

        internal Host Db => _setup.ServiceProvider.GetRequiredService<Host>();

        internal ScimDeviceAdministration<Host> Grants
            => _setup.ServiceProvider.GetRequiredService<ScimDeviceAdministration<Host>>();

        internal List<string> Ids { get; } = [];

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
                        path = "/Devices/" + Ids[0],
                        data = JsonSerializer.Deserialize<JsonElement>(DeactivatePatch),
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
            var type = ScimDeviceResourceTypes.Device;
            var store = _setup.ServiceProvider.GetRequiredService<IScimResourceService>();
            var data = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        active = true,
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

        internal async Task<GrantReply> ReadAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            using var reply = await Client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);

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
            PendingOne = await SubmitAsync(HttpMethod.Patch, "Devices/" + Ids[0], DeactivatePatch, cancellationToken);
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
            RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);

            return queued
                .Headers
                .GetValues("Set-Txn")
                .Single();
        }
    }
}
