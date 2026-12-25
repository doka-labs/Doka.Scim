using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    private sealed class DeliveryJourney : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };
        private readonly ScimSqliteFile _database;
        private readonly AsyncServiceScope _scope;
        private readonly ScimResourceTypeDefinition _selected;
        private readonly ScimResourceTypeDefinition _unbound;
        private string _path = string.Empty;

        private DeliveryJourney(
            bool custom,
            ScimSqliteFile database
        )
        {
            _database = database;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Services.AddScimTestChallenge();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            var services = builder.Services;
            services.AddSingleton<IScimProvisioningAccessResolver, OwnerAccess>();
            services.AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
            services.AddDbContext<DbContext>(options => options.UseSqlite(
                database.ConnectionString,
                sqlite => sqlite.UseScim()));

            services
                .AddScimTestTransport()
                .AddScimResourceStore<DbContext>();

            services.AddSingleton<IDataProtectionProvider>(new ScimReplaceableKeyRing());
            services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
            services.AddSingleton<IScimFdoTransferProtection, ScimFdoTransferProtection>();
            var sensor = new ScimResourceTypeDefinition("Sensor", "/Sensors", s_type.BaseSchema, s_type.Extensions);
            _selected = custom
                ? sensor
                : s_type;

            _unbound = custom
                ? s_type
                : sensor;

            services.AddScimTestChannels(new ScimResourceCatalog([_selected]), "tenant");
            Recipient = new TestOwner(_selected.Name);
            services.AddSingleton(Recipient);
            services.AddScimFdoOwner<DbContext, TestOwner>(
                custom
                    ? ScimFdoOwnerRoute.ForCollection(
                        _selected,
                        "tenant",
                        "network",
                        "configured-owner",
                        "voucher-handoff",
                        1)
                    : new ScimFdoOwnerRoute("tenant", "network", "configured-owner", "voucher-handoff", 1));

            _app = builder.Build();
            _app.Use(async (http, next) =>
            {
                http.User = new ClaimsPrincipal(
                    new ClaimsIdentity([new Claim(ClaimTypes.Name, s_scope.ActorId)], "fixture"));

                await next();
            });

            _app.MapScimIdentities(resourceTypes: [_selected]);
            _scope = _app.Services.CreateAsyncScope();
            Db = _scope.ServiceProvider.GetRequiredService<DbContext>();
        }

        internal TestOwner Recipient { get; }
        internal DbContext Db { get; }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _scope.DisposeAsync();
            await _app.StopAndDisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<DeliveryJourney> ArrangeAsync(
            bool custom,
            DeliveryStep before,
            CancellationToken cancellationToken
        )
        {
            var database = await ScimSqliteFile.CreateAsync(cancellationToken);
            var journey = new DeliveryJourney(custom, database);
            await journey._app.StartAsync(cancellationToken);
            journey._client.BaseAddress = new Uri(journey._app.Urls.Single());
            await journey.Db.Database.EnsureCreatedAsync(cancellationToken);
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal Task<ScimResourceSnapshot> CreateOnUnboundTypeAsync(
            CancellationToken cancellationToken
        ) => _scope
            .ServiceProvider
            .GetRequiredService<EfScimStore<DbContext>>()
            .CreateAsync(s_scope, _unbound, Body(Fdo, new { fdoVoucher = FirstVoucher }, _unbound), cancellationToken);

        internal async Task<HttpResponseMessage> PostAsync(
            CancellationToken cancellationToken
        )
        {
            var payload = JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { _selected.BaseSchema.Id, Fdo },
                    ["active"] = true,
                    [Fdo] = new { fdoVoucher = FirstVoucher },
                });

            using var content = new StringContent(payload, Encoding.UTF8, "application/scim+json");
            var created = await _client.PostAsync(_selected.Endpoint, content, cancellationToken);
            await created.Content.LoadIntoBufferAsync(cancellationToken);
            if (created.StatusCode != HttpStatusCode.Created)
            {
                return created;
            }

            using var document = JsonDocument.Parse(await created.Content.ReadAsStringAsync(cancellationToken));
            _path = _selected.Endpoint
                + "/"
                + document
                    .RootElement
                    .GetProperty("id")
                    .GetString();

            return created;
        }

        internal Task<ScimDeliveryProgress> DispatchAsync(
            CancellationToken cancellationToken
        ) => _app
            .Services
            .GetServices<IScimDeliveryRegistration>()
            .Single()
            .Resolve(_scope.ServiceProvider)
            .DispatchAsync(cancellationToken);

        internal async Task<HttpResponseMessage> PatchVoucherAsync(
            string value,
            CancellationToken cancellationToken
        )
        {
            var body = JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimMessageUris.PatchOp },
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path = Fdo + ":fdoVoucher",
                            value,
                        },
                    },
                });

            using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");

            return await _client.PatchAsync(_path, content, cancellationToken);
        }

        internal Task<HttpResponseMessage> ReadVoucherAsync(
            CancellationToken cancellationToken
        ) => _client.GetAsync(_path + "?attributes=id," + Fdo + ":fdoVoucher", cancellationToken);

        internal Task<List<ScimFdoTransferRecord>> TransfersAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimFdoTransferRecord>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        private async Task ReplayAsync(
            DeliveryStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == DeliveryStep.CreateOnUnboundType)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateOnUnboundTypeAsync(cancellationToken));
            if (before == DeliveryStep.Post)
            {
                return;
            }

            using (var created = await PostAsync(cancellationToken))
            {
                created.EnsureSuccessStatusCode();
            }

            if (before == DeliveryStep.Dispatch)
            {
                return;
            }

            await DispatchAsync(cancellationToken);
            if (before == DeliveryStep.DispatchAgain)
            {
                return;
            }

            await DispatchAsync(cancellationToken);
            if (before == DeliveryStep.PatchInvalidVoucher)
            {
                return;
            }

            using (var rejected = await PatchVoucherAsync("{... voucher ...}", cancellationToken))
            {
                if (rejected.StatusCode != HttpStatusCode.BadRequest)
                {
                    throw new InvalidOperationException("The arranged voucher was expected to be refused.");
                }
            }

            if (before == DeliveryStep.DispatchAfterInvalidVoucher)
            {
                return;
            }

            await DispatchAsync(cancellationToken);
            if (before == DeliveryStep.PatchVoucher)
            {
                return;
            }

            using (var updated = await PatchVoucherAsync(SecondVoucher, cancellationToken))
            {
                updated.EnsureSuccessStatusCode();
            }

            if (before == DeliveryStep.ReadVoucher)
            {
                return;
            }

            using var read = await ReadVoucherAsync(cancellationToken);
            read.EnsureSuccessStatusCode();
        }
    }
}
