using System.Data;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A network backend whose rows live in a database of its own withdraws a deleted device only with a matching
/// durable receipt and never revokes new or foreign contributions.
/// </summary>
public abstract partial class ScimDeviceDeletePolicySpecification<TServer>
{
    [Theory]
    [DatabaseLines("repeat")]
    [DatabaseLines("stale")]
    [DatabaseLines("unproved")]
    [DatabaseLines("missing")]
    public async Task DeleteAsync_DeviceWithAnIndependentBackend_StagesAPendingWithdrawal(
        int databaseLevel,
        int efLevel,
        string scenario
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var backend = await IndependentBackend.StartAsync(Server, databaseLevel, efLevel, scenario);
        await using var test = await backend.StartFixtureAsync(database);
        var id = await test.CreateAsync();
        await SeedAsync(backend.Db, id, false);

        // Act
        await test.Service.DeleteAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, null, TestCancellationToken);

        // Assert
        var entry = await test.JournalAsync(id);
        Assert.Contains(MappingLinks(entry), link => link is { Kind: "device-pending-withdrawal", BindingRevision: 7 });
        var work = await test
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(entry.OperationId, work.OperationId);
        Assert.Equal(ScimDeliveryState.Pending, work.State);
        Assert.Equal(
            3,
            await backend
                .Db
                .Set<Contribution>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("stale", ScimDeliveryState.Blocked)]
    [DatabaseLines("unproved", ScimDeliveryState.Unknown)]
    [DatabaseLines("missing", ScimDeliveryState.Blocked)]
    public async Task DispatchAsync_IndependentBackendWithoutAMatchingDurableReceipt_BlocksWithoutRevoking(
        int databaseLevel,
        int efLevel,
        string scenario,
        ScimDeliveryState state
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var backend = await IndependentBackend.StartAsync(Server, databaseLevel, efLevel, scenario);
        await using var test = await backend.StartFixtureAsync(database);
        await backend.ArrangeDeletedAsync(test);
        var dispatcher = test.Registration.Resolve(test.Services);

        // Act
        var result = await dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, result);
        var blocked = await test
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Null(blocked.EvidenceId);
        Assert.Equal(state, blocked.State);
        Assert.Equal(
            3,
            await backend
                .Db
                .Set<Contribution>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IndependentBackendThatRepeatsTheWithdrawal_RetriesAndKeepsTheForeignContributions(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var backend = await IndependentBackend.StartAsync(Server, databaseLevel, efLevel, "repeat");
        await using var test = await backend.StartFixtureAsync(database);
        await backend.ArrangeDeletedAsync(test);
        var dispatcher = test.Registration.Resolve(test.Services);

        // Act
        var result = await dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Retrying, result);
        Assert.Equal(
            ["foreign", "local"],
            await backend
                .Db
                .Set<Contribution>()
                .AsNoTracking()
                .OrderBy(row => row.Owner)
                .Select(row => row.Owner)
                .ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepeatedWithdrawalWithANewContribution_ConfirmsWithTheDurableReceipt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var backend = await IndependentBackend.StartAsync(Server, databaseLevel, efLevel, "repeat");
        await using var test = await backend.StartFixtureAsync(database);
        var work = await backend.ArrangeRetriedAsync(test);
        var dispatcher = test.Registration.Resolve(test.Services);

        // Act
        var result = await dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, result);
        var receipt = await backend
            .Db
            .Set<Receipt>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(work.Id, receipt.Operation);
        var done = await test
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(receipt.Proof.ToString("N"), done.EvidenceId);
        Assert.Equal(2, done.Attempts);
        Assert.Equal(
            8,
            (await backend
                .Db
                .Set<Contribution>()
                .AsNoTracking()
                .SingleAsync(row => row.Owner == "idp", TestCancellationToken)).Version);

        Assert.Equal(
            3,
            await backend
                .Db
                .Set<Contribution>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AfterTheConfirmedRepeatedWithdrawal_IsIdle(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var backend = await IndependentBackend.StartAsync(Server, databaseLevel, efLevel, "repeat");
        await using var test = await backend.StartFixtureAsync(database);
        await backend.ArrangeRetriedAsync(test);
        var dispatcher = test.Registration.Resolve(test.Services);
        RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));

        // Act
        var result = await dispatcher.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, result);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_ConfirmedWithdrawalByItsOwner_ShowsTheReceiptEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var backend = await IndependentBackend.StartAsync(Server, databaseLevel, efLevel, "repeat");
        await using var test = await backend.StartFixtureAsync(database);
        var work = await backend.ArrangeRetriedAsync(test);
        var dispatcher = test.Registration.Resolve(test.Services);
        RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));
        if (dispatcher is not EfScimDeliveryDispatcher<Store> administration)
        {
            throw new InvalidOperationException("The arranged value is no EfScimDeliveryDispatcher.");
        }

        // Act
        var status = await administration.InspectAsync(OwnerScope, work.Id, new ReceiptReader(), TestCancellationToken);

        // Assert
        var receipt = await backend
            .Db
            .Set<Receipt>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(
            receipt.Proof.ToString("N"),
            Assert.IsType<ScimTargetDeliveryStatus>(status)
                .EvidenceId);
    }

    [Theory]
    [DatabaseLines("tenant", "different")]
    [DatabaseLines("another", "agent")]
    public async Task InspectAsync_ConfirmedWithdrawalByAnotherActorOrTenant_ReturnsNothing(
        int databaseLevel,
        int efLevel,
        string tenant,
        string actor
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var backend = await IndependentBackend.StartAsync(Server, databaseLevel, efLevel, "repeat");
        await using var test = await backend.StartFixtureAsync(database);
        var work = await backend.ArrangeRetriedAsync(test);
        var dispatcher = test.Registration.Resolve(test.Services);
        RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));
        if (dispatcher is not EfScimDeliveryDispatcher<Store> administration)
        {
            throw new InvalidOperationException("The arranged value is no EfScimDeliveryDispatcher.");
        }

        // Act
        var status = await administration.InspectAsync(
            new ScimProvisioningScope(tenant, "idp", actor),
            work.Id,
            new ReceiptReader(),
            TestCancellationToken);

        // Assert
        Assert.Null(status);
    }

    /// <summary>
    /// A network backend whose rows live in a database of their own, so it is independent of the store; the scenario
    /// decides how it answers withdrawals, and "missing" leaves the backend unregistered.
    /// </summary>
    private sealed class IndependentBackend : IAsyncDisposable
    {
        private readonly Backend _backend;
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly string _scenario;

        private IndependentBackend(
            ScimTestDatabase database,
            DbConnection connection,
            DbContextOptions<Local> options,
            string scenario
        )
        {
            _database = database;
            _connection = connection;
            _scenario = scenario;
            Db = new Local(options);
            _backend = new Backend(options, scenario);
        }

        internal Local Db { get; }

        private string DeviceId { get; set; } = "";

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<IndependentBackend> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            string scenario
        )
        {
            // WHY: The backend is independent of the store only when its rows live in a database of their own.
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var builder = new DbContextOptionsBuilder<Local>();
            database.UseHost(builder, connection);
            var backend = new IndependentBackend(database, connection, builder.Options, scenario);
            await backend.Db.Database.EnsureCreatedAsync(TestCancellationToken);

            return backend;
        }

        internal Task<Fixture> StartFixtureAsync(
            ScimTestDatabase database
        ) => Fixture.StartAsync(
            database,
            false,
            new Policy { External = true },
            _scenario == "missing"
                ? null
                : _backend);

        /// <summary>Creates the device, seeds its three contributions in the backend and deletes it.</summary>
        internal async Task<ScimDeliveryMessage> ArrangeDeletedAsync(
            Fixture test
        )
        {
            DeviceId = await test.CreateAsync();
            await SeedAsync(Db, DeviceId, false);
            await test.Service.DeleteAsync(
                OwnerScope,
                ScimDeviceResourceTypes.Device,
                DeviceId,
                null,
                TestCancellationToken);

            if (_scenario == "stale")
            {
                await Db
                    .Set<Contribution>()
                    .Where(row => row.Owner == "idp")
                    .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Version, 8), TestCancellationToken);
            }

            return await test
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken);
        }

        /// <summary>
        /// Deletes, lets the first dispatch retry, adds the new contribution of the base source again and moves the
        /// clock past the retry delay.
        /// </summary>
        internal async Task<ScimDeliveryMessage> ArrangeRetriedAsync(
            Fixture test
        )
        {
            var work = await ArrangeDeletedAsync(test);
            RequireOutcome(
                ScimDeliveryProgress.Retrying,
                await test
                    .Registration
                    .Resolve(test.Services)
                    .DispatchAsync(TestCancellationToken));

            Db.Add(
                new Contribution
                {
                    Id = Guid.NewGuid(),
                    Owner = "idp",
                    Device = DeviceId,
                    Binding = BindingId,
                    Version = 8,
                });

            await Db.SaveChangesAsync(TestCancellationToken);
            test.Clock.Advance();

            return work;
        }
    }

    private sealed class Backend : IScimDeviceNetworkBackend
    {
        private readonly DbContextOptions<Local> _options;
        private readonly string _scenario;

        public Backend(
            DbContextOptions<Local> options,
            string scenario
        )
        {
            _options = options;
            _scenario = scenario;
        }

        public bool CanRepeatUnknown => _scenario == "repeat";

        public async Task<bool> IsCurrentAsync(
            ScimDeviceWithdrawal job,
            CancellationToken cancellationToken
        )
        {
            await using var db = new Local(_options);

            return await db
                    .Set<Receipt>()
                    .AnyAsync(row => row.Operation == job.Operation.MessageId, cancellationToken)
                || await db
                    .Set<Contribution>()
                    .AnyAsync(
                        row => row.Device == job.Operation.ResourceId
                            && row.Owner == job.Operation.Source
                            && row.Binding == job.BindingId
                            && row.Version == job.BindingRevision,
                        cancellationToken);
        }

        public async Task<ScimDeviceWithdrawalProof?> WithdrawAsync(
            ScimDeviceWithdrawal job,
            CancellationToken cancellationToken
        )
        {
            await using var db = new Local(_options);
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

            var old = await db
                .Set<Receipt>()
                .FindAsync([job.Operation.MessageId], cancellationToken);

            if (old is not null)
            {
                return new ScimDeviceWithdrawalProof(job, old.Proof);
            }

            if (_scenario == "unproved")
            {
                return new ScimDeviceWithdrawalProof(
                    job with { BindingRevision = job.BindingRevision + 1 },
                    Guid.NewGuid());
            }

            var removed = await db
                .Set<Contribution>()
                .Where(row => row.Device == job.Operation.ResourceId
                    && row.Owner == job.Operation.Source
                    && row.Binding == job.BindingId
                    && row.Version == job.BindingRevision)
                .ExecuteDeleteAsync(cancellationToken);

            if (removed != 1)
            {
                return null;
            }

            var proof = Guid.NewGuid();
            db.Add(
                new Receipt
                {
                    Operation = job.Operation.MessageId,
                    Proof = proof,
                });

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return null;
        }
    }

    private sealed class ReceiptReader : IScimTargetAdministration
    {
        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => administrator.ActorId == OwnerScope.ActorId;

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetStreamKey stream
        ) => administrator.ActorId == OwnerScope.ActorId;

        public bool CanReconcile(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => false;

        public Task<ScimVerifiedTargetEffect?> VerifyAppliedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Receipt inspection must never reconcile effects.");
    }
}
