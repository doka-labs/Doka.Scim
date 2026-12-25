using Doka.AspNetCore.Scim;
using Microsoft.Extensions.Hosting;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The hosted journal cleanup honors the retention boundary and the current policy of each source, while the
/// separate outbox message of an expired journal entry stays deliverable.
/// </summary>
public abstract class ScimJournalRetentionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimJournalRetentionSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task GetRetentionAsync_DefaultPolicy_KeepsTheJournalForNinetyDays(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);

        // Act
        var status = await retention.RetentionOfAsync(ScimJournalRetentionValues.RetentionHost.Current);

        // Assert
        Assert.Equal(TimeSpan.FromDays(90), status.Retention);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetRetentionAsync_ContextWithoutTracking_StoresTheNewRetention(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(
            database,
            QueryTrackingBehavior.NoTracking,
            cancellationToken);

        // Act
        await retention.SetRetentionAsync(TimeSpan.FromDays(100));

        // Assert
        var status = await retention.RetentionOfAsync(ScimJournalRetentionValues.RetentionHost.Longer);
        Assert.Equal(TimeSpan.FromDays(100), status.Retention);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_OneTickBeforeTheBoundary_RemovesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);
        await retention.ArrangeBeforeTheBoundaryAsync();

        // Act
        var removed = await retention.PurgeOnceAsync();

        // Assert
        Assert.Equal(0, removed);
        Assert.Contains("target label", await retention.ReadPendingPayloadAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines(false, 129)]
    [DatabaseLines(true, 0)]
    public async Task GetRetentionAsync_AtTheBoundary_CountsOnlyTheEntriesOfTheShorterPolicyAsExpired(
        int databaseLevel,
        int efLevel,
        bool longer,
        int expired
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);
        await retention.ArrangeAtTheBoundaryAsync();

        // Act
        var status = await retention.RetentionOfAsync(
            longer
                ? ScimJournalRetentionValues.RetentionHost.Longer
                : ScimJournalRetentionValues.RetentionHost.Current);

        // Assert
        Assert.Equal(expired, status.ExpiredEntries);
    }

    [Theory]
    [DatabaseLines]
    public async Task StartAsync_HostedCleanup_PurgesTheExpiredEntriesInBatchesOf128(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);
        await retention.ArrangeAtTheBoundaryAsync();

        // Act
        await retention.RunCleanupAsync();

        // Assert
        Assert.Equal([128, 1, 0], retention.Batches);
    }

    [Theory]
    [DatabaseLines]
    public async Task StartAsync_HostedCleanup_RecordsTheRemovalAndKeepsTheLongerRetainedJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);
        await retention.ArrangeAtTheBoundaryAsync();

        // Act
        await retention.RunCleanupAsync();

        // Assert
        var status = await retention.RetentionOfAsync(ScimJournalRetentionValues.RetentionHost.Current);
        Assert.Equal(retention.Clock.GetUtcNow(), status.LastRemoval);
        Assert.Equal(129, status.ExpiredRemoved);
        Assert.Equal(0, status.ExpiredEntries);
        Assert.Empty(
            await retention.ReadJournalAsync(ScimJournalRetentionValues.RetentionHost.Current, retention.UserId));

        Assert.Single(
            await retention.ReadJournalAsync(ScimJournalRetentionValues.RetentionHost.Longer, retention.IndependentId));

        Assert.Equal(1, await retention.ReadUserRevisionAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadBacklogAsync_AfterTheCleanup_ShowsTheSeparateOutboxMessageAtTheBoundaryAge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);
        await retention.ArrangeAtTheBoundaryAsync();
        await retention.RunCleanupAsync();

        // Act
        var backlog = await retention.Delivery.ReadBacklogAsync(cancellationToken);

        // Assert
        Assert.Equal(1, backlog.Pending);
        Assert.Equal(TimeSpan.FromDays(90), backlog.OldestAge);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AfterTheCleanup_DeliversTheOutboxMessageWithItsLabel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);
        await retention.ArrangeAtTheBoundaryAsync();
        await retention.RunCleanupAsync();

        // Act
        var progress = await retention.Delivery.DispatchAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(retention.PendingMessage, retention.Receiver.MessageId);
        Assert.Equal("target label", retention.Receiver.DisplayName);
        var drained = await retention.Delivery.ReadBacklogAsync(cancellationToken);
        Assert.Equal(0, drained.Open);
        Assert.Null(drained.OldestAge);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AfterTheDeliveredOutboxMessage_IsIdleAndKeepsTheRemovalCount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var retention = await RetentionHost.StartAsync(database, cancellationToken);
        await retention.ArrangeAtTheBoundaryAsync();
        await retention.RunCleanupAsync();
        RequireOutcome(ScimDeliveryProgress.Confirmed, await retention.Delivery.DispatchAsync(cancellationToken));

        // Act
        var progress = await retention.Delivery.DispatchAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.Equal(
            129,
            (await retention.RetentionOfAsync(ScimJournalRetentionValues.RetentionHost.Current)).ExpiredRemoved);
    }

    /// <summary>Throws when an arranged step did not end with the expected outcome.</summary>
    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "The arranged step ended with " + actual + " instead of " + expected + ".");
        }
    }

    /// <summary>
    /// A host with a fixed clock, the journal of one user and 128 groups of the current source under the default
    /// policy, one user of a source with a longer retention, and the separate outbox message of the user.
    /// </summary>
    private sealed class RetentionHost : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly IHost _host;
        private readonly BatchReceipts _receipts;
        private AsyncServiceScope? _deliveryScope;
        private bool _started;

        private RetentionHost(
            IHost host,
            Clock clock,
            ScimDeliveryProfile profile,
            BatchReceipts receipts,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            Clock = clock;
            Profile = profile;
            _receipts = receipts;
            _cancellationToken = cancellationToken;
        }

        internal Clock Clock { get; }

        private ScimDeliveryProfile Profile { get; }

        internal Receiver Receiver { get; } = new();

        internal string UserId { get; private set; } = "";

        internal string IndependentId { get; private set; } = "";

        internal string PendingMessage { get; private set; } = "";

        /// <summary>Gets the removed counts of the cleanup batches in the order they ran.</summary>

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        internal int[] Batches => _receipts.Results.ToArray();

        /// <summary>Gets the dispatcher of the separate outbox on the fixed clock, in a scope of its own.</summary>
        internal EfScimDeliveryDispatcher<JournalContext> Delivery
        {
            get
            {
                if (field is null)
                {
                    _deliveryScope = _host.Services.CreateAsyncScope();
                    field = new EfScimDeliveryDispatcher<JournalContext>(
                        _deliveryScope.Value.ServiceProvider.GetRequiredService<EfScimStore<JournalContext>>(),
                        Profile,
                        Receiver,
                        Clock,
                        new ScimDeliveryOptions());
                }

                return field;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_deliveryScope is { } scope)
            {
                await scope.DisposeAsync();
            }

            if (_started)
            {
                await _host.StopAsync(CancellationToken.None);
            }

            _host.Dispose();
        }

        internal static Task<RetentionHost> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        ) => StartAsync(database, QueryTrackingBehavior.TrackAll, cancellationToken);

        internal static async Task<RetentionHost> StartAsync(
            ScimTestDatabase database,
            QueryTrackingBehavior tracking,
            CancellationToken cancellationToken
        )
        {
            var clock = new Clock();
            var profile = new ScimDeliveryProfile(
                "tenant",
                "idp",
                "app",
                "account",
                1,
                ScimIdentityResourceTypes.User,
                [new ScimFilterPath(null, "displayName", null)]);

            var builder = Host.CreateApplicationBuilder();
            builder.Services.AddScimTestBudget();
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<ScimJournalPolicy, Audit>();
            builder.Services.AddSingleton(profile);
            builder.Services.AddDbContext<JournalContext>(options =>
            {
                database.UseHost(options);
                options.UseQueryTrackingBehavior(tracking);
            });

            builder.Services.AddScimResourceStore<JournalContext>("Proof_");
            builder.Services.AddScoped<IScimResourceMapping<JournalContext>, ScimDeliveryMapping<JournalContext>>();
            var receipts = new BatchReceipts();
            var maintenance =
                builder.Services.Single(service => service.ServiceType == typeof(IScimJournalMaintenance));

            var activate = maintenance.ImplementationFactory
                ?? throw new InvalidOperationException("Expected a scoped maintenance factory.");

            builder.Services.AddScoped<IScimJournalMaintenance>(provider
                => new ObservedMaintenance((IScimJournalMaintenance)activate(provider), receipts));

            builder.Services.AddScimProvider();
            var retention = new RetentionHost(builder.Build(), clock, profile, receipts, cancellationToken);
            await retention.SeedAsync();

            return retention;
        }

        internal async Task<ScimJournalRetentionStatus> RetentionOfAsync(
            ScimProvisioningScope scope
        )
        {
            await using var read = _host.Services.CreateAsyncScope();

            return await read
                .ServiceProvider
                .GetRequiredService<IScimJournal>()
                .GetRetentionAsync(scope, _cancellationToken);
        }

        /// <summary>
        /// Gives the longer source a retention of 100 days and moves the clock one tick short of 90 days.
        /// </summary>
        internal async Task ArrangeBeforeTheBoundaryAsync()
        {
            await SetRetentionAsync(TimeSpan.FromDays(100));
            Clock.Advance(TimeSpan.FromDays(90) - TimeSpan.FromTicks(1));
        }

        /// <summary>Sets the retention of the longer source.</summary>
        internal async Task SetRetentionAsync(
            TimeSpan retention
        )
        {
            await using var setup = _host.Services.CreateAsyncScope();
            await setup
                .ServiceProvider
                .GetRequiredService<IScimJournal>()
                .SetRetentionAsync(ScimJournalRetentionValues.RetentionHost.Longer, retention, _cancellationToken);
        }

        internal async Task<int> PurgeOnceAsync()
        {
            await using var setup = _host.Services.CreateAsyncScope();

            return await setup
                .ServiceProvider
                .GetRequiredService<IScimJournalMaintenance>()
                .PurgeDueAsync(1, _cancellationToken);
        }

        internal async Task<string> ReadPendingPayloadAsync()
        {
            await using var read = _host.Services.CreateAsyncScope();
            var pending = await read
                .ServiceProvider
                .GetRequiredService<JournalContext>()
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .Select(row => new
                {
                    Id = EF.Property<string>(row, "Id"),
                    Payload = EF.Property<string>(row, "Payload"),
                })
                .SingleAsync(_cancellationToken);

            PendingMessage = pending.Id;

            return pending.Payload;
        }

        /// <summary>
        /// Checks that nothing expires one tick before the boundary and then moves the clock onto it.
        /// </summary>
        internal async Task ArrangeAtTheBoundaryAsync()
        {
            await ArrangeBeforeTheBoundaryAsync();
            RequireOutcome(0, await PurgeOnceAsync());
            if (!(await ReadPendingPayloadAsync()).Contains("target label", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The pending payload does not carry the target label.");
            }

            Clock.Advance(TimeSpan.FromTicks(1));
        }

        /// <summary>Starts the host and waits until its cleanup ran a batch that removed nothing.</summary>
        internal async Task RunCleanupAsync()
        {
            await _host.StartAsync(_cancellationToken);
            _started = true;

            await _receipts.Drained.Task.WaitAsync(_cancellationToken);
        }

        internal async Task<IReadOnlyList<ScimJournalRevision>> ReadJournalAsync(
            ScimProvisioningScope scope,
            string id
        )
        {
            await using var read = _host.Services.CreateAsyncScope();
            var page = await read
                .ServiceProvider
                .GetRequiredService<IScimJournal>()
                .ReadAsync(
                    scope,
                    "User",
                    id,
                    0,
                    10,
                    null,
                    null,
                    _cancellationToken);

            return page.Entries;
        }

        internal async Task<long?> ReadUserRevisionAsync()
        {
            await using var read = _host.Services.CreateAsyncScope();
            var user = await read
                .ServiceProvider
                .GetRequiredService<EfScimStore<JournalContext>>()
                .GetUserAsync(ScimJournalRetentionValues.RetentionHost.Current, UserId, _cancellationToken);

            return user?.Revision;
        }

        private async Task SeedAsync()
        {
            await using var setup = _host.Services.CreateAsyncScope();
            await setup
                .ServiceProvider
                .GetRequiredService<JournalContext>()
                .Database
                .EnsureCreatedAsync(_cancellationToken);

            var store = setup.ServiceProvider.GetRequiredService<IScimResourceStore>();
            UserId = (await store.CreateUserAsync(
                ScimJournalRetentionValues.RetentionHost.Current,
                new ScimUserCreate("alpha", DisplayName: "target label"),
                _cancellationToken)).Id;

            for (var index = 0; index < 128; index++)
            {
                await store.CreateGroupAsync(
                    ScimJournalRetentionValues.RetentionHost.Current,
                    new ScimGroupCreate("Group " + index.ToString(CultureInfo.InvariantCulture)),
                    _cancellationToken);
            }

            IndependentId = (await store.CreateUserAsync(
                ScimJournalRetentionValues.RetentionHost.Longer,
                new ScimUserCreate("alpha"),
                _cancellationToken)).Id;
        }
    }

    private sealed class BatchReceipts
    {
        internal ConcurrentQueue<int> Results { get; } = new();
        internal TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ObservedMaintenance : IScimJournalMaintenance
    {
        private readonly IScimJournalMaintenance _journal;
        private readonly BatchReceipts _receipts;

        public ObservedMaintenance(
            IScimJournalMaintenance journal,
            BatchReceipts receipts
        )
        {
            _journal = journal;
            _receipts = receipts;
        }

        public async Task<int> PurgeDueAsync(
            int maximumEntries,
            CancellationToken cancellationToken
        )
        {
            var removed = await _journal.PurgeDueAsync(maximumEntries, cancellationToken);
            if (maximumEntries == 128)
            {
                _receipts.Results.Enqueue(removed);
                if (removed == 0)
                {
                    _receipts.Drained.TrySetResult();
                }
            }

            return removed;
        }
    }

    private sealed class JournalContext : DbContext
    {
        public JournalContext(
            DbContextOptions<JournalContext> options
        ) : base(options) { }
    }

    private sealed class Audit : ScimJournalPolicy
    {
        public override bool Allows(
            ScimProvisioningScope scope,
            ScimJournalAction permission,
            string? resourceType,
            string? resourceId
        ) => scope.ActorId == "auditor";
    }

    private sealed class Clock : TimeProvider
    {
        private long _ticks = new DateTimeOffset(
            2025,
            1,
            1,
            0,
            0,
            0,
            TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        internal void Advance(
            TimeSpan by
        ) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private sealed class Receiver : IScimTargetReceiver
    {
        internal string? MessageId { get; private set; }
        internal string? DisplayName { get; private set; }
        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(operation is { Tenant: "tenant", Source: "idp", Target: "app" });

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            MessageId = operation.MessageId;
            DisplayName = values
                .GetProperty(ScimIdentitySchemas.User.Id + ":displayName")
                .GetString();

            return Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
        }
    }
}
