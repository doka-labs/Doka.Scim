using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedTransactionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimSharedTransactionSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");

    private sealed record Behavior(
        bool AttemptCommit,
        bool LaterFailure
    );

    private sealed class Store : DbContext
    {
        public Store(
            DbContextOptions<Store> options
        ) : base(options) { }
    }

    private sealed class Target : DbContext
    {
        public Target(
            DbContextOptions<Target> options
        ) : base(options) { }

        public DbSet<Account> Accounts => Set<Account>();
    }

    private sealed class Account
    {
        public int Id { get; init; }
        public string Subject { get; init; } = string.Empty;
        public string? Login { get; set; }
    }

    // WHY: The service container creates the mapping.
    [UsedImplicitly]
    private sealed class Mapping : IScimResourceMapping<Target>
    {
        private readonly Behavior _behavior;

        public Mapping(
            Behavior behavior
        )
        {
            _behavior = behavior;
        }

        public async Task StageAsync(
            Target context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            context.Accounts.Add(
                new Account
                {
                    Subject = IdOf(
                        change.After ?? throw new InvalidOperationException("The mapping only stages creations.")),
                });

            if (_behavior.AttemptCommit)
            {
                var transaction = context.Database.CurrentTransaction
                    ?? throw new InvalidOperationException("The mapping runs outside the store transaction.");

                await transaction.CommitAsync(cancellationToken);
            }
        }
    }

    private sealed class FollowingMapping : IScimResourceMapping<Store>
    {
        private readonly Behavior _behavior;

        public FollowingMapping(
            Behavior behavior
        )
        {
            _behavior = behavior;
        }

        public Task StageAsync(
            Store context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        ) => _behavior.LaterFailure
            ? throw new InvalidOperationException("Rollback change.After staging both contexts.")
            : Task.CompletedTask;
    }

    /// <summary>
    /// A host whose store context is also the profile target; the profile mapping runs either in the store
    /// transaction or in a second context on the shared connection.
    /// </summary>
    private sealed class ProfileRig : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly IServiceScope _lifetime;

        private ProfileRig(
            ScimTestDatabase database,
            DbConnection connection,
            ServiceProvider provider
        )
        {
            _database = database;
            _connection = connection;
            Provider = provider;
            _lifetime = provider.CreateScope();
            Context = _lifetime.ServiceProvider.GetRequiredService<Target>();
            Writer = _lifetime.ServiceProvider.GetRequiredService<IScimResourceService>();
        }

        internal ScimTestDatabase Database => _database;

        internal ServiceProvider Provider { get; }

        internal Target Context { get; }

        internal IScimResourceService Writer { get; }

        public async ValueTask DisposeAsync()
        {
            _lifetime.Dispose();
            await Provider.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<ProfileRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool shared,
            ScimProfileProjection<Account> projection,
            Func<Target, ScimProvisioningScope, string, CancellationToken, Task<ScimProfileTarget<Account>?>> resolve,
            Action<IServiceCollection>? configure = null
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var services = new ServiceCollection()
                .AddDbContext<Target>(options => database.UseHost(options, connection))
                .AddScimResourceStore<Target>();

            configure?.Invoke(services);
            if (shared)
            {
                services.AddScimSharedProfileMapping<Target, Target, Account>(
                    projection,
                    (_, sql, options) => database.UseHost(options, sql),
                    resolve);
            }
            else
            {
                services.AddScimProfileMapping(projection, resolve);
            }

            var rig = new ProfileRig(database, connection, services.BuildServiceProvider());
            await rig.Context.Database.EnsureCreatedAsync(TestCancellationToken);

            return rig;
        }

        internal Task<Account[]> ReadAccountsAsync() => Context
            .Accounts
            .AsNoTracking()
            .ToArrayAsync(TestCancellationToken);
    }

    /// <summary>
    /// A host whose resource mapping stages accounts in a second context of the store transaction, followed by a
    /// store mapping that may fail after both contexts staged.
    /// </summary>
    private sealed class StagingRig : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly AsyncServiceScope _lifetime;

        private StagingRig(
            ScimTestDatabase database,
            DbConnection connection,
            ServiceProvider provider
        )
        {
            _database = database;
            _connection = connection;
            Provider = provider;
            _lifetime = provider.CreateAsyncScope();
            Primary = _lifetime.ServiceProvider.GetRequiredService<Store>();
            var targetOptions = new DbContextOptionsBuilder<Target>();
            database.UseHost(targetOptions, connection);
            Target = new Target(targetOptions.Options);
        }

        internal ServiceProvider Provider { get; }

        internal Store Primary { get; }

        internal Target Target { get; }

        private IScimResourceService Writer => _lifetime.ServiceProvider.GetRequiredService<IScimResourceService>();

        internal EfScimStore<Store> Channel => _lifetime.ServiceProvider.GetRequiredService<EfScimStore<Store>>();

        public async ValueTask DisposeAsync()
        {
            await Target.DisposeAsync();
            await _lifetime.DisposeAsync();
            await Provider.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static Task<StagingRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            Behavior behavior,
            bool withProfile
        ) => StartAsync(server, databaseLevel, efLevel, behavior, withProfile, _ => { });

        /// <summary>Starts a rig whose store and shared target context options a test extends.</summary>
        internal static async Task<StagingRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            Behavior behavior,
            bool withProfile,
            Action<DbContextOptionsBuilder> extend,
            Action<ScimTestDatabase, DbContextOptionsBuilder>? changeTarget = null
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var services = new ServiceCollection()
                .AddDbContext<Store>(options => extend(database.UseHost(options, connection)))
                .AddScimResourceStore<Store>()
                .AddSingleton(behavior)
                .AddScimSharedTransactionMapping<Store, Target, Mapping>((_, shared, options) =>
                {
                    extend(database.UseHost(options, shared));
                    changeTarget?.Invoke(database, options);
                });

            if (withProfile)
            {
                services.AddScimSharedProfileMapping<Store, Target, Account>(
                    new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "account-profile", "1")
                        .Text("userName", account => account.Login)
                        .Compile(),
                    (_, shared, options) => database.UseHost(options, shared),
                    async (application, _, id, callbackCancellationToken) => new ScimProfileTarget<Account>(
                        await application.Accounts.SingleAsync(
                            account => account.Subject == id,
                            callbackCancellationToken),
                        _ => true));
            }

            services.AddScoped<IScimResourceMapping<Store>, FollowingMapping>();
            var rig = new StagingRig(database, connection, services.BuildServiceProvider());
            await rig.Primary.Database.EnsureCreatedAsync(TestCancellationToken);
            await rig
                .Target
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(TestCancellationToken);

            return rig;
        }

        internal Task<ScimResourceSnapshot> CreateAliceAsync() => Writer.CreateAsync(
            new ScimProvisioningScope("tenant", "source", "admin"),
            ScimIdentityResourceTypes.User,
            ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice"}
                    """u8.ToArray(),
                ScimIdentityResourceTypes.User),
            TestCancellationToken);

        internal Task<Account[]> ReadAccountsAsync() => Target
            .Accounts
            .AsNoTracking()
            .ToArrayAsync(TestCancellationToken);
    }
}
