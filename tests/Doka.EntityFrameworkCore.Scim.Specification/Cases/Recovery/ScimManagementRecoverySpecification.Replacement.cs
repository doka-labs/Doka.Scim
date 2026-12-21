namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManagementRecoverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_TargetLockCollision_Returns503AndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await LockRun.StartAsync(Server, databaseLevel, efLevel);
        run.Collision.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => run.AdvanceAsync(run.Target));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error, exactMatch: false)
                .Status);

        Assert.Empty(await run.Db.Targets.ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_AfterTheRolledBackTargetLock_ConfirmsTheReplacement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await LockRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(LockStage.Collided);

        // Act
        var committed = await run.AdvanceAsync(run.Target);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, committed.State);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_DuplicateDuringACollision_ReturnsTheCommittedReceipt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await LockRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(LockStage.Confirmed);
        run.Collision.Armed = true;

        // Act
        var duplicate = await run.AdvanceAsync(run.Target);

        // Assert
        Assert.Equal(run.Committed?.Receipt, duplicate.Receipt);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_OtherDecisionRevisionDuringACollision_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await LockRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(LockStage.Duplicated);
        run.Collision.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => run.AdvanceAsync(
            run.Target with { DecisionRevision = run.Target.DecisionRevision + 1 }));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error, exactMatch: false)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_OtherActorDuringACollision_Returns403AfterTheLockAndAddsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await LockRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(LockStage.OtherRevisionRefused);
        run.Collision.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => run.Service.AdvanceAsync(
            new ScimProvisioningScope("company", "hr", "other"),
            run.Id,
            run.Target,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.False(run.Collision.Armed);
        Assert.Single(await run.Db.Targets.ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task HistoryAsync_AfterEveryCollidingAttempt_RecordsTheAcceptanceAndOneConfirmation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await LockRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(LockStage.Denied);

        // Act
        var history = await run.Service.HistoryAsync(Scope, run.Id, run.Target, -1, 8, TestCancellationToken);

        // Assert
        Assert.Equal([ScimResumeState.Accepted, ScimResumeState.Confirmed], history.Select(row => row.State));
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAndAdvanceAsync_TwoConcurrentDispatches_ConfirmWithTheSameReceipt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var options = await CreateSharedStoreAsync(database);

        // Act
        var results = await DispatchTwiceAsync(options);

        // Assert
        Assert.All(results, row => Assert.Equal(ScimResumeState.Confirmed, row.State));
        Assert.Equal(results[0].Receipt, results[1].Receipt);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAndAdvanceAsync_TwoConcurrentDispatches_HaveOneDurableEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var options = await CreateSharedStoreAsync(database);

        // Act
        await DispatchTwiceAsync(options);

        // Assert
        await using var inspector = new Db(options);
        Assert.Equal(1, await inspector.Targets.CountAsync(TestCancellationToken));
        var changes = await CreateService(inspector, new Compensation { Available = true })
            .HistoryAsync(
                Scope,
                ScimManagementRecoveryValues.SharedIntent.OperationId,
                ScimManagementRecoveryValues.Replacement,
                -1,
                8,
                TestCancellationToken);

        Assert.Equal([ScimResumeState.Accepted, ScimResumeState.Confirmed], changes.Select(row => row.State));
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_IrreversibleLossWithoutACompensationGrant_BlocksAndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var loss = await LossRun.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var progress = await loss.AdvanceAsync();

        // Assert
        Assert.Equal("missing-compensation-grant", progress.Blocker);
        Assert.Empty(await loss.Db.Targets.ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_CompensationGrantedButIncarnationOccupied_BlocksOnTheOccupation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var loss = await LossRun.StartAsync(Server, databaseLevel, efLevel);
        await loss.AdvanceAsync();
        (loss.Area.Available, loss.Area.Occupied) = (true, true);

        // Act
        var progress = await loss.AdvanceAsync();

        // Assert
        Assert.Equal("target-occupied", progress.Blocker);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_CompensationGrantedAndIncarnationVacant_ConfirmsWithOneTargetAndNoJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var loss = await LossRun.StartAsync(Server, databaseLevel, efLevel);
        await loss.AdvanceAsync();
        (loss.Area.Available, loss.Area.Occupied) = (true, true);
        await loss.AdvanceAsync();
        loss.Area.Occupied = false;

        // Act
        var progress = await loss.AdvanceAsync();

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, progress.State);
        Assert.Single(await loss.Db.Targets.ToArrayAsync(TestCancellationToken));
        Assert.Empty(
            await loss
                .Db
                .Set<ScimJournalEntry>()
                .ToArrayAsync(TestCancellationToken));
    }

    private static async Task<DbContextOptions<Db>> CreateSharedStoreAsync(
        ScimTestDatabase database
    )
    {
        var options = HostBuilder<Db>(database)
            .UseScimStore()
            .Options;

        await using var setup = new Db(options);
        await setup.Database.EnsureCreatedAsync(TestCancellationToken);

        return options;
    }

    /// <summary>Accepts and advances the same replacement from two contexts at the same moment.</summary>
    private static async Task<ScimResumeProgress[]> DispatchTwiceAsync(
        DbContextOptions<Db> options
    )
    {
        var area = new Compensation { Available = true };
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = Enumerable
            .Range(0, 2)
            .Select(_ => Task.Run(
                async () =>
                {
                    await using var db = new Db(options);
                    var service = CreateService(db, area);
                    await start.Task;
                    await service.AcceptAsync(Scope, ScimManagementRecoveryValues.SharedIntent, TestCancellationToken);

                    return await service.AdvanceAsync(
                        Scope,
                        ScimManagementRecoveryValues.SharedIntent.OperationId,
                        ScimManagementRecoveryValues.Replacement,
                        TestCancellationToken);
                },
                TestCancellationToken))
            .ToArray();

        start.SetResult();

        return await Task.WhenAll(runs);
    }

    private enum LockStage
    {
        Accepted,
        Collided,
        Confirmed,
        Duplicated,
        OtherRevisionRefused,
        Denied,
    }

    /// <summary>
    /// An accepted replacement whose target lock update can be made to collide once, as a concurrent writer would.
    /// </summary>
    private sealed class LockRun : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private LockStage _stage = LockStage.Accepted;

        private LockRun(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            Db = new Db(
                HostBuilder<Db>(database, connection)
                    .UseScimStore()
                    .AddInterceptors(Collision)
                    .Options);

            Service = CreateService(Db, new Compensation { Available = true });
        }

        internal TargetLockCollision Collision { get; } = new();

        internal Db Db { get; }

        internal EfScimManagementRecovery<Db> Service { get; }

        internal ScimResumeTarget Target { get; } = ScimManagementRecoveryValues.Replacement;

        internal Guid Id { get; } = Guid.NewGuid();

        internal ScimResumeProgress? Committed { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<LockRun> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var run = new LockRun(database, connection);
            await run.Db.Database.EnsureCreatedAsync(TestCancellationToken);
            await run.Service.AcceptAsync(
                Scope,
                new ScimResumeIntent(run.Id, "restore", [run.Target]),
                TestCancellationToken);

            return run;
        }

        /// <summary>Moves the replacement through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            LockStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal Task<ScimResumeProgress> AdvanceAsync(
            ScimResumeTarget target
        ) => Service.AdvanceAsync(Scope, Id, target, TestCancellationToken);

        // WHY: Every attempt arms the collision again and runs against the receipt the confirmed stage committed.
        private async Task EnterAsync(
            LockStage stage
        )
        {
            switch (stage)
            {
                case LockStage.Collided:
                    Collision.Armed = true;
                    _ = await Record.ExceptionAsync(() => AdvanceAsync(Target));
                    break;
                case LockStage.Confirmed:
                    Committed = await AdvanceAsync(Target);
                    break;
                case LockStage.Duplicated:
                    Collision.Armed = true;
                    await AdvanceAsync(Target);
                    break;
                case LockStage.OtherRevisionRefused:
                    Collision.Armed = true;
                    _ = await Record.ExceptionAsync(() => AdvanceAsync(
                        Target with { DecisionRevision = Target.DecisionRevision + 1 }));

                    break;
                case LockStage.Denied:
                    Collision.Armed = true;
                    _ = await Record.ExceptionAsync(() => Service.AdvanceAsync(
                        new ScimProvisioningScope("company", "hr", "other"),
                        Id,
                        Target,
                        TestCancellationToken));

                    break;
                case LockStage.Accepted:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }

    /// <summary>
    /// An accepted replacement of a removed account under a new incarnation; the compensation area decides whether
    /// a separate grant exists and whether the incarnation is still occupied.
    /// </summary>
    private sealed class LossRun : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly Guid _id = Guid.NewGuid();

        private readonly ScimResumeTarget _target = ScimManagementRecoveryValues.CreateTarget("local-key") with
        {
            Action = ScimResumeAction.ProvisionReplacement,
            PreviousIncarnation = "removed",
            Incarnation = "fresh",
        };

        private LossRun(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            Db = new Db(
                HostBuilder<Db>(database, connection)
                    .UseScimStore()
                    .Options);
        }

        internal Compensation Area { get; } = new();

        internal Db Db { get; }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<LossRun> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var loss = new LossRun(database, connection);
            await loss.Db.Database.EnsureCreatedAsync(TestCancellationToken);
            await CreateService(loss.Db, loss.Area)
                .AcceptAsync(
                    Scope,
                    new ScimResumeIntent(loss._id, "replacement-authorized", [loss._target]),
                    TestCancellationToken);

            return loss;
        }

        internal Task<ScimResumeProgress> AdvanceAsync() => CreateService(Db, Area)
            .AdvanceAsync(Scope, _id, _target, TestCancellationToken);
    }
}
