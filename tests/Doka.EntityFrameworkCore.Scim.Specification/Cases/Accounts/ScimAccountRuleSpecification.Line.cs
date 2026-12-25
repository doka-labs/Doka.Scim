using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    /// <summary>
    /// Two accounts of an application behind one registration of the account projection. Every registration starts
    /// with a new context, so it is also a restart of the application.
    /// </summary>
    private sealed partial class AccountLine : IAsyncDisposable, IDbContextFactory<RecipientDb>
    {
        internal const string Incarnation = "0b5f3a1e-5d0c-4b7e-9d43-1f7a7c6f0a11";

        private readonly ScimTestDatabase _database;
        private readonly RecipientEffects _effects = new();
        private readonly ScimTestDatabase? _recipient;
        private IServiceScope? _access;
        private long? _generation;
        private ServiceProvider? _provider;
        private Func<Task>? _restart;

        private AccountLine(
            ScimTestDatabase database,
            ScimTestDatabase? recipient,
            ScimAccountPath path
        )
        {
            _database = database;
            _recipient = recipient;
            Path = path;
            Receiver = new RecordingReceiver(new EfScimFencedTarget<RecipientDb>(this, _effects));
        }

        private ScimAccountPath Path { get; }

        internal Host Host { get; } = new() { Next = Alice };
        internal LineClock Clock { get; } = new();
        internal IncidentLog Incidents { get; } = new();
        internal ConcurrentQueue<string> Log { get; } = new();
        internal RecordingReceiver Receiver { get; }

        internal IServiceProvider Services => _access?.ServiceProvider
            ?? throw new InvalidOperationException("The case registered no account policy.");

        internal AppDb Db => Services.GetRequiredService<AppDb>();
        internal EfScimStore<AppDb> Store => Services.GetRequiredService<EfScimStore<AppDb>>();

        internal ScimAccountAdministration<AppDb> Admin
            => Services.GetRequiredService<ScimAccountAdministration<AppDb>>();

        internal IScimDeliveryDispatcher Dispatcher => Services
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(Services);

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            if (_recipient is not null)
            {
                await _recipient.DisposeAsync();
            }

            await _database.DisposeAsync();
        }

        public RecipientDb CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<RecipientDb>();
            (_recipient ?? throw new InvalidOperationException("Only a durable case has a recipient."))
                .UseHost(builder);

            return new RecipientDb(builder.Options);
        }

        internal static ScimAccountIdentity Identity(
            string account
        ) => new(account, Incarnation);

        internal static async Task<AccountLine> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            ScimAccountPath path
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var recipient = path == ScimAccountPath.Durable
                ? await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken)
                : null;

            var line = new AccountLine(database, recipient, path);
            await using (var db = line.OpenStore())
            {
                await db.Database.EnsureCreatedAsync(TestCancellationToken);
                db.Accounts.AddRange(Seed());
                await db.SaveChangesAsync(TestCancellationToken);
            }

            if (recipient is not null)
            {
                await using var target = line.CreateDbContext();
                await target.Database.EnsureCreatedAsync(TestCancellationToken);
                target.Accounts.AddRange(Seed());
                await target.SaveChangesAsync(TestCancellationToken);
            }

            return line;
        }

        private AppDb OpenStore()
        {
            var builder = new DbContextOptionsBuilder<AppDb>();
            builder.LogTo(Log.Enqueue);
            _database
                .UseHost(builder)
                .UseScimStore("Ru_");

            return new AppDb(builder.Options);
        }

        /// <summary>Creates a group before the policy that maps it exists.</summary>
        internal async Task<string> CreateGroupAsync(
            ScimProvisioningScope scope,
            string name
        )
        {
            await using var db = OpenStore();
            var store = new EfScimStore<AppDb>(db, new ScimUserNamePreparation(), Clock, [], [], []);

            return (await store.CreateGroupAsync(scope, new ScimGroupCreate(name), TestCancellationToken)).Id;
        }

        /// <summary>Restarts the application with the policy and the managed profile.</summary>
        internal async Task RegisterAsync(
            ScimAccountPolicy policy,
            ScimManagedProfile<AppAccount>? profile = null,
            ScimDeliveryOptions? options = null,
            IScimResourceMapping<AppDb>? mapping = null
        )
        {
            await StopAsync();
            _restart = () => RegisterAsync(policy, profile, options, mapping);
            Host.Profile = profile?.Projection ?? Host.Profile;
            _effects.Profile = Host.Profile;
            var services = new ServiceCollection()
                .AddScoped(_ => OpenStore())
                .AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>()
                .AddSingleton<TimeProvider>(Clock)
                .AddScoped<EfScimStore<AppDb>>()
                .AddSingleton(Host)
                .AddSingleton(Receiver)
                .AddSingleton<IScimIncidentSink>(Incidents);

            _ = Path switch
            {
                ScimAccountPath.SameContext => services.AddScimAccountProjection<AppDb, Host>(policy),
                ScimAccountPath.SharedConnection => services.AddScimSharedAccountProjection<AppDb, AppDb, Host>(
                    policy,
                    (_, connection, builder) => _database.UseHost(builder, connection)),
                ScimAccountPath.Durable => services.AddScimDurableAccountProjection<AppDb, Host, RecordingReceiver>(
                    policy,
                    "account-admin",
                    options: options),
                _ => throw new InvalidOperationException("The case names no known registration."),
            };

            if (profile is not null)
            {
                services.AddScimManagedProfile<AppDb, AppAccount>(profile);
            }

            if (mapping is not null
                && Path == ScimAccountPath.SharedConnection)
            {
                services.AddScoped(provider => ScimSharedTransactionMapping.Bind<AppDb, AppDb>(
                    provider,
                    (_, connection, builder) => _database.UseHost(builder, connection),
                    mapping));
            }
            else if (mapping is not null)
            {
                services.AddSingleton(mapping);
            }

            _provider = services.BuildServiceProvider();
            _access = _provider.CreateScope();
            if (Path == ScimAccountPath.Durable
                && _generation < policy.Generation)
            {
                await ActivateAsync(options ?? new ScimDeliveryOptions());
            }

            _generation = policy.Generation;
        }

        /// <summary>
        /// Activates the delivery policy of the registered generation in place of the one the former worker stored.
        /// </summary>
        private async Task ActivateAsync(
            ScimDeliveryOptions options
        )
        {
            // WHY: The first unit of a pipeline stores the policy of its own worker, so a pipeline that never ran
            // has nothing to replace.
            if (!await Db
                .Set<ScimDeliveryPolicyRow>()
                .AnyAsync(TestCancellationToken))
            {
                return;
            }

            if (!await ((EfScimDeliveryDispatcher<AppDb>)Dispatcher).ActivatePolicyAsync(
                new ScimProvisioningScope("tenant", "account-admin", "admin"),
                options.PolicyRevision,
                (_, _, _, _) => true,
                _generation,
                TestCancellationToken))
            {
                throw new InvalidOperationException("The delivery policy of the new generation was not activated.");
            }
        }

        /// <summary>Starts the application again with the registration it had.</summary>
        internal Task RestartAsync() => _restart?.Invoke()
            ?? throw new InvalidOperationException("The case registered no account policy.");

        /// <summary>
        /// Lets the application grant a right of its own while the next effect is between its read and its change.
        /// The returned task completes once that grant is stored.
        /// </summary>
        internal Task GrantBesideTheNextEffect(
            string right
        ) => ChangeBesideTheNextEffect(() => ChangeLocallyAsync(account => account.LocalRights = Join(
            Split(account.LocalRights)
                .Append(right))));

        /// <summary>
        /// Starts another change while the next effect is between its read and its change. The returned task
        /// completes once that change is stored.
        /// </summary>
        private Task ChangeBesideTheNextEffect(
            Func<Task> change
        )
        {
            var stored = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Host.BeforeApply = async () =>
            {
                Host.BeforeApply = null;

                // WHY: SQLite waits for the lock inside the provider, so the writer needs a thread of its own.
                var other = Task.Run(change, TestCancellationToken);
                _ = other.ContinueWith(
                    done => done.IsCompletedSuccessfully
                        ? stored.TrySetResult()
                        : stored.TrySetException(
                            done.Exception?.InnerException
                            ?? new InvalidOperationException("The other change was cancelled.")),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);

                await using var observer = OpenStore();
                await ScimLockWait.BlockedOrDoneAsync(observer, other, TestCancellationToken);
            };

            return stored.Task;
        }

        /// <summary>
        /// Starts a SCIM write of another worker while the next effect is between its read and its change.
        /// </summary>
        internal Task StoreBesideTheNextEffect(
            Func<EfScimStore<AppDb>, Task> write
        )
        {
            var provider = _provider ?? throw new InvalidOperationException("The case registered no account policy.");

            return ChangeBesideTheNextEffect(async () =>
            {
                for (var attempt = 0;; attempt++)
                {
                    await using var worker = provider.CreateAsyncScope();
                    try
                    {
                        await write(worker.ServiceProvider.GetRequiredService<EfScimStore<AppDb>>());

                        return;
                    }
                    catch (ScimProtocolException ex) when (ex.Status == 503 && attempt < 5)
                    {
                        // WHY: The engine rolled the write back for the unit it raced with; a client repeats it.
                    }
                }
            });
        }

        /// <summary>
        /// Waits for a source write that ran beside a reconciliation and sends it again when the worker refused it.
        /// </summary>
        /// <remarks>
        /// WHY: A worker with new rules refuses a source write until the account follows them. Whether the write
        /// reaches the account before or after the reconciliation depends on the locks of the engine.
        /// </remarks>
        internal async Task FinishBesideReconciliationAsync(
            Task other,
            Func<EfScimStore<AppDb>, Task> write
        )
        {
            try
            {
                await other;
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains(
                "requires an authorized reconciliation",
                StringComparison.Ordinal))
            {
                var provider = _provider
                    ?? throw new InvalidOperationException("The case registered no account policy.");

                await using var worker = provider.CreateAsyncScope();
                await write(worker.ServiceProvider.GetRequiredService<EfScimStore<AppDb>>());
            }
        }

        /// <summary>Repeats a change in a restarted application when the engine rolled the first attempt
        /// back.</summary>
        internal async Task WithRetryAsync(
            Func<Task> change
        )
        {
            try
            {
                await change();
            }
            catch (Exception ex) when (ex is ScimProtocolException { Status: 503 or 409 or 412 }
                || _database.IsLockFailure(ex))
            {
                await RestartAsync();
                await change();
            }
        }

        private static AppAccount[] Seed() =>
        [
            new() { Key = Alice },
            new() { Key = Bob },
            new() { Key = Carol },
        ];

        private async Task StopAsync()
        {
            _access?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
    }
}
