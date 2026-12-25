using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The store, local and backend contexts, contributions, receipts, policy, backends and fixture the device delete
/// cases share.
/// </summary>
public abstract partial class ScimDeviceDeletePolicySpecification<TServer>
{
    private static async Task SeedAsync(
        DbContext db,
        string id,
        bool noOwned
    )
    {
        foreach (var owner in noOwned
            ? new[] { "local", "foreign" }
            : ["local", "foreign", "idp"])
        {
            db.Add(
                new Contribution
                {
                    Id = Guid.NewGuid(),
                    Owner = owner,
                    Device = id,
                    Binding = BindingId,
                    Version = 7,
                });
        }

        await db.SaveChangesAsync(TestCancellationToken);
    }

    private static void Configure(
        ModelBuilder builder
    )
    {
        builder
            .Entity<Contribution>()
            .HasKey(row => row.Id);

        builder
            .Entity<Receipt>()
            .HasKey(row => row.Operation);
    }

    private sealed class RecordingBackend : IScimDeviceNetworkBackend
    {
        internal List<ScimDeviceWithdrawal> Seen { get; } = [];
        internal int Authorizations { get; private set; }
        public bool CanRepeatUnknown => true;

        public Task<bool> IsCurrentAsync(
            ScimDeviceWithdrawal withdrawal,
            CancellationToken cancellationToken
        )
        {
            Authorizations++;
            return Task.FromResult(true);
        }

        public Task<ScimDeviceWithdrawalProof?> WithdrawAsync(
            ScimDeviceWithdrawal withdrawal,
            CancellationToken cancellationToken
        )
        {
            Seen.Add(withdrawal);

            return Task.FromResult<ScimDeviceWithdrawalProof?>(
                new ScimDeviceWithdrawalProof(withdrawal, Guid.NewGuid()));
        }
    }

    // WHY: The service container creates the receiver.
    [UsedImplicitly]
    private sealed class Ordinary : IScimTargetReceiver
    {
        public bool CanRepeatUnknown => false;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        ) => Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
    }

    private sealed class Policy : IScimDeviceDeletePolicy<DbContext>
    {
        internal List<ScimDeviceDeleteIntent> Seen { get; } = [];
        internal bool External { get; init; }
        internal bool Invalid { get; init; }

        public async Task<ScimDeviceDeleteAssessment?> StageAsync(
            DbContext db,
            ScimDeviceDeleteIntent intent,
            CancellationToken cancellationToken
        )
        {
            Seen.Add(intent);
            var proof = Guid.NewGuid();
            var owned = await db
                .Set<Contribution>()
                .SingleOrDefaultAsync(
                    row => row.Owner == intent.Target.Source && row.Device == intent.DeviceId,
                    cancellationToken);

            var outcome = External
                ? ScimDeviceDeleteDisposition.RequiresBackend
                : owned is null
                    ? ScimDeviceDeleteDisposition.NoFurtherEffect
                    : ScimDeviceDeleteDisposition.WithdrawnLocally;

            if (!External
                && owned is not null)
            {
                db.Remove(owned);
            }

            db.Add(
                new Receipt
                {
                    Operation = intent.OperationId,
                    Proof = proof,
                });

            return new ScimDeviceDeleteAssessment(
                Invalid
                    ? intent with { DeviceId = "another" }
                    : intent,
                outcome,
                BindingId,
                7,
                proof);
        }
    }

    private sealed class Contribution
    {
        public Guid Id { get; init; }
        public string Owner { get; init; } = "";
        public string Device { get; init; } = "";
        public Guid Binding { get; init; }
        public long Version { get; init; }
    }

    private sealed class Receipt
    {
        public string Operation { get; init; } = "";
        public Guid Proof { get; init; }
    }

    private sealed class Store : DbContext
    {
        public Store(
            DbContextOptions<Store> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => Configure(modelBuilder);
    }

    private sealed class Local : DbContext
    {
        public Local(
            DbContextOptions<Local> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => Configure(modelBuilder);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _time = new(
            2026,
            1,
            2,
            3,
            4,
            5,
            TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _time;
        internal void Advance() => _time = _time.AddSeconds(3);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ServiceProvider _container;
        private readonly IServiceScope _scope;

        private Fixture(
            DbConnection connection,
            ServiceProvider container
        )
        {
            _connection = connection;
            _container = container;
            _scope = container.CreateScope();
        }

        internal ServiceProvider Container => _container;
        internal IServiceProvider Services => _scope.ServiceProvider;
        internal Clock Clock => (Clock)Services.GetRequiredService<TimeProvider>();
        internal Store Db => Services.GetRequiredService<Store>();
        internal IScimResourceService Service => Services.GetRequiredService<IScimResourceService>();
        internal IScimDeliveryRegistration Registration => Services.GetRequiredService<IScimDeliveryRegistration>();

        public async ValueTask DisposeAsync()
        {
            _scope.Dispose();
            await _container.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<Fixture> StartAsync(
            ScimTestDatabase database,
            bool shared,
            Policy? policy,
            IScimDeviceNetworkBackend? backend,
            bool ordinary = false,
            ScimDeviceDeleteTarget? route = null
        )
        {
            route ??= Route;
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var services = new ServiceCollection().AddDbContext<Store>(options => database
                .UseHost(options, connection)
                .UseScimStore());

            services.AddSingleton<TimeProvider>(new Clock());
            services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
            services.AddScimResourceStore<Store>();
            if (policy is not null)
            {
                services.AddSingleton(policy);
                if (shared)
                {
                    services.AddScimSharedDeviceDeletePolicy<Store, Local, Policy>(
                        route,
                        (_, con, builder) => database.UseHost(builder, con));
                }
                else
                {
                    services.AddScimDeviceDeletePolicy<Store, Policy>(route);
                }
            }

            if (ordinary)
            {
                services.AddScimTargetDelivery<Store, Ordinary>(
                    new ScimDeliveryProfile(
                        Route.Tenant,
                        Route.Source,
                        Route.Target,
                        Route.Mapping,
                        Route.Generation,
                        ScimDeviceResourceTypes.Device,
                        []));
            }

            if (backend is not null)
            {
                services.AddKeyedSingleton(route, backend);
            }

            var test = new Fixture(connection, services.BuildServiceProvider());
            await test.Db.Database.EnsureCreatedAsync(TestCancellationToken);

            return test;
        }

        internal async Task<string> CreateAsync(
            ScimResourceTypeDefinition? type = null
        )
        {
            type ??= ScimDeviceResourceTypes.Device;
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        active = true,
                    }),
                type);

            return Assert.IsType<string>(
                (await Service.CreateAsync(OwnerScope, type, input, TestCancellationToken))
                .Resource
                .GetProperty("id")
                .GetString(),
                exactMatch: false);
        }

        internal Task SeedAsync(
            string id,
            bool noOwned
        ) => ScimDeviceDeletePolicySpecification<TServer>.SeedAsync(Db, id, noOwned);

        internal Task<ScimJournalEntry> JournalAsync(
            string id
        ) => Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(row => row.ResourceId == id && row.Operation == "delete", TestCancellationToken);
    }
}
