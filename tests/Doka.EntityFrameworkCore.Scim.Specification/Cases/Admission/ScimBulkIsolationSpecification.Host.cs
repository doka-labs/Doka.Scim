using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Bulk;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBulkIsolationSpecification<TServer>
{
    private const string Authorized = "authorized";
    private const string Committed = "committed";
    private const string SameContext = "same-context";
    private const string SharedTransaction = "shared-transaction";
    private const string DurableDelivery = "durable-delivery";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private static ScimProvisioningScope PairScope => new("one", "source", "actor");
    private static Uri ServiceBase => new("https://pair.example/scim");

    private static object DisplayNamePatch(
        string id,
        string? name
    ) => new
    {
        method = "PATCH",
        path = "/Users/" + id,
        data = new
        {
            schemas = new[] { PatchSchema },
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path = "displayName",
                    value = name,
                },
            },
        },
    };

    private static ScimBulkCommand DisplayNameCommand(
        string id
    ) => new(
        "PATCH",
        ScimIdentityResourceTypes.User,
        id,
        JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { PatchSchema },
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "displayName",
                        value = "renamed",
                    },
                },
            }),
        null);

    private sealed class Lab : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };

        private Lab(
            WebApplication app,
            Gate gate,
            Receiver receiver
        )
        {
            _app = app;
            Gate = gate;
            Receiver = receiver;
        }

        internal Gate Gate { get; }
        internal Receiver Receiver { get; }

        /// <summary>Gets resources the lab disposes after its host, such as the database of the case.</summary>
        internal List<IAsyncDisposable> Owned { get; } = [];

        internal EfScimAdmissionCoordinator<Store> Admission
            => _app.Services.GetRequiredService<EfScimAdmissionCoordinator<Store>>();

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAndDisposeAsync();
            foreach (var owned in Owned)
            {
                await owned.DisposeAsync();
            }
        }

        internal static Task<Lab> StartAsync(
            ScimTestDatabase database,
            string integration,
            CancellationToken cancellationToken
        ) => StartAsync(database, integration, false, cancellationToken);

        internal static async Task<Lab> StartAsync(
            ScimTestDatabase database,
            string integration,
            bool sharedAdmission,
            CancellationToken cancellationToken
        )
        {
            // WHY: The option callbacks below are kept by the service registrations; they bind the methods of the
            // database instead of capturing the variable that the case disposes.
            Func<DbContextOptionsBuilder, DbContextOptionsBuilder> useHost = database.UseHost;
            Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useConnection = database.UseHost;
            var gate = new Gate();
            var receiver = new Receiver();
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Logging.ClearProviders();
            ScimChallengeAuthentication.Register(builder.Services);
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Services.AddDbContext<Store>(options => useHost(options)
                .UseScimStore("Pair_")
                .AddInterceptors(gate));

            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<Store>();

            builder.Services.AddSingleton(gate);
            builder.Services.AddSingleton(receiver);
            builder.Services.AddSingleton<IScimBulkHostIsolation>(gate);
            builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(gate);
            builder.Services.AddSingleton<IScimProvisioningAccessResolver>(gate);
            builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, PairScope.TenantId);
            if (integration == SameContext)
            {
                builder.Services.AddScoped<IScimResourceMapping<Store>, StoreEffects>();
            }
            else if (integration == SharedTransaction)
            {
                builder.Services.AddScimSharedTransactionMapping<Store, Application, ApplicationEffects>((_,
                    connection,
                    options) => useConnection(options, connection));
            }
            else if (integration == DurableDelivery)
            {
                builder.Services.AddScimTargetDelivery<Store, Receiver>(
                    new ScimDeliveryProfile(
                        PairScope.TenantId,
                        PairScope.SourceId,
                        "application",
                        "labels",
                        1,
                        ScimIdentityResourceTypes.User,
                        [new ScimFilterPath(null, "displayName", null)]));
            }

            if (sharedAdmission)
            {
                builder.Services.AddScimSharedAdmission<Store>();
            }

            var app = builder.Build();
            var lab = new Lab(app, gate, receiver);
            try
            {
                app.Use(async (http, next) =>
                {
                    http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "pair")], "test"));
                    await HostTransactions.RunAsync(http, gate, next);
                });

                var routes = app.MapGroup("/scim");
                routes.MapScimDiscovery();
                routes.MapScimBulk();
                routes.MapScimIdentities();
                await using (var scope = app.Services.CreateAsyncScope())
                {
                    await scope
                        .ServiceProvider
                        .GetRequiredService<Store>()
                        .GetService<IRelationalDatabaseCreator>()
                        .CreateTablesAsync(cancellationToken);
                }

                await app.StartAsync(cancellationToken);
                lab._client.BaseAddress = new Uri(app.Urls.Single() + "/scim/");

                return lab;
            }
            catch
            {
                await lab.DisposeAsync();
                throw;
            }
        }

        internal async Task<string[]> CreateUsersAsync(
            CancellationToken cancellationToken
        )
        {
            var ids = new string[2];
            for (var index = 0; index < ids.Length; index++)
            {
                var body = JsonSerializer.Serialize(
                    new
                    {
                        schemas = new[] { ScimIdentitySchemas.User.Id },
                        userName = "person" + index,
                    });

                using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");
                using var response = await _client.PostAsync(
                    new Uri("Users", UriKind.Relative),
                    content,
                    cancellationToken);

                if (response.StatusCode != HttpStatusCode.Created)
                {
                    throw new InvalidOperationException("The arranged user was not created.");
                }

                using var created = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
                ids[index] = created
                        .RootElement
                        .GetProperty("id")
                        .GetString()
                    ?? throw new InvalidOperationException("The created user has no id.");
            }

            Gate.Reset();

            return ids;
        }

        internal async Task<TResult> ReadAsync<TResult>(
            Func<Store, Task<TResult>> read
        )
        {
            await using var scope = _app.Services.CreateAsyncScope();
            return await read(scope.ServiceProvider.GetRequiredService<Store>());
        }

        internal async Task<(HttpStatusCode Status, JsonDocument Body)> PostBulkAsync(
            string[] ids,
            string?[] names,
            CancellationToken cancellationToken
        )
        {
            var body = JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { BulkSchema },
                    Operations = ids
                        .Select((id, index) => DisplayNamePatch(id, names[index]))
                        .ToArray(),
                });

            using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            using var response = await _client.PostAsync(new Uri("Bulk", UriKind.Relative), content, cancellationToken);

            return (response.StatusCode,
                JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken)));
        }

        internal async Task<JsonDocument> PatchBothAsync(
            string[] ids,
            string?[] names,
            CancellationToken cancellationToken
        )
        {
            var (status, body) = await PostBulkAsync(ids, names, cancellationToken);
            if (status != HttpStatusCode.OK)
            {
                body.Dispose();
                throw new InvalidOperationException("The Bulk request failed with " + status + ".");
            }

            return body;
        }
    }

    private sealed class Store : DbContext
    {
        public Store(
            DbContextOptions<Store> options
        ) : base(options) { }

        public DbSet<Effect> Effects => Set<Effect>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => Effect.Configure(modelBuilder);
    }

    private sealed class Application : DbContext
    {
        public Application(
            DbContextOptions<Application> options
        ) : base(options) { }

        public DbSet<Effect> Effects => Set<Effect>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => Effect.Configure(modelBuilder);
    }

    private sealed class Effect
    {
        public int Id { get; init; }
        public string Subject { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;

        internal static void Configure(
            ModelBuilder modelBuilder
        )
        {
            var entity = modelBuilder.Entity<Effect>();
            entity.ToTable("HostPairEffects");
            entity
                .Property(row => row.Subject)
                .HasMaxLength(64);

            entity
                .Property(row => row.Label)
                .HasMaxLength(64);

            entity
                .HasIndex(row => row.Label)
                .IsUnique();
        }

        internal static Effect? From(
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after
        ) => before is not null && after is not null && after.Resource.TryGetProperty("displayName", out var label)
            ? new Effect
            {
                Subject = Assert.IsType<string>(
                    after
                        .Resource
                        .GetProperty("id")
                        .GetString(),
                    exactMatch: false),
                Label = Assert.IsType<string>(label.GetString(), exactMatch: false),
            }
            : null;
    }
}
