namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimResumeSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimResumeSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_DuplicateSimultaneousApprovals_ConfirmEveryCallerWithOneReceipt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = await SeedAsync(database, cancellationToken);

        // Act
        var rows = await AcceptAndAdvanceSimultaneouslyAsync(options, cancellationToken);

        // Assert
        Assert.All(rows, row => Assert.Equal(ScimResumeState.Confirmed, row.State));
        Assert.Single(
            rows
                .Select(row => row.Receipt)
                .Distinct());
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_DuplicateSimultaneousApprovals_ApplyTheLocalTargetOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = await SeedAsync(database, cancellationToken);

        // Act
        _ = await AcceptAndAdvanceSimultaneouslyAsync(options, cancellationToken);

        // Assert
        await using var check = new Db(options);
        Assert.Equal(2, (await check.Accounts.SingleAsync(cancellationToken)).Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task HistoryAsync_AfterDuplicateSimultaneousApprovals_HoldsOneAcceptanceAndOneConfirmation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = await SeedAsync(database, cancellationToken);

        // Act
        await AcceptAndAdvanceSimultaneouslyAsync(options, cancellationToken);

        // Assert
        await using var check = new Db(options);
        var history = await Service(check)
            .HistoryAsync(
                ScimResumeValues.Scope,
                ScimResumeValues.Intent.OperationId,
                ScimResumeValues.Target,
                -1,
                10,
                cancellationToken);

        Assert.Equal([ScimResumeState.Accepted, ScimResumeState.Confirmed], history.Select(h => h.State));
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_FirstLookupEndedByASerializationFailure_AcceptsTheIntent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = await SeedAsync(database, cancellationToken);
        var failure = new FirstOperationLookupFailure();
        await using var db = new Db(
            new DbContextOptionsBuilder<Db>(options).AddInterceptors(failure)
                .Options);

        // Act
        await Service(db)
            .AcceptAsync(ScimResumeValues.Scope, ScimResumeValues.Intent, cancellationToken);

        // Assert
        await using var check = new Db(options);
        var history = await Service(check)
            .HistoryAsync(
                ScimResumeValues.Scope,
                ScimResumeValues.Intent.OperationId,
                ScimResumeValues.Target,
                -1,
                10,
                cancellationToken);

        Assert.True(failure.Failed);
        Assert.Equal([ScimResumeState.Accepted], history.Select(h => h.State));
    }

    private static async Task<DbContextOptions<Db>> SeedAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    )
    {
        var builder = new DbContextOptionsBuilder<Db>();
        database.UseHost(builder);
        var options = builder.UseScimStore("Resume_")
            .Options;

        await using var setup = new Db(options);
        await setup.Database.EnsureCreatedAsync(cancellationToken);
        setup.Accounts.Add(
            new Account
            {
                Id = 1,
                Revision = 1,
            });

        await setup.SaveChangesAsync(cancellationToken);

        return options;
    }

    /// <summary>Lets three callers accept and advance the same intent at once, released by one gate.</summary>
    private static async Task<ScimResumeProgress[]> AcceptAndAdvanceSimultaneouslyAsync(
        DbContextOptions<Db> options,
        CancellationToken cancellationToken
    )
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable
            .Range(0, 3)
            .Select(_ => Task.Run(
                async () =>
                {
                    await using var db = new Db(options);
                    var service = Service(db);
                    await gate.Task;
                    await service.AcceptAsync(ScimResumeValues.Scope, ScimResumeValues.Intent, cancellationToken);

                    return await service.AdvanceAsync(
                        ScimResumeValues.Scope,
                        ScimResumeValues.Intent.OperationId,
                        ScimResumeValues.Target,
                        cancellationToken);
                },
                cancellationToken))
            .ToArray();

        gate.SetResult();

        return await Task.WhenAll(tasks);
    }

    private static EfScimManagementRecovery<Db> Service(
        Db db
    ) => new(new EfScimStore<Db>(db, new ScimUserNamePreparation(), TimeProvider.System, []), [new Projection()]);

    private sealed class Db : DbContext
    {
        public Db(
            DbContextOptions<Db> options
        ) : base(options) { }

        public DbSet<Account> Accounts => Set<Account>();

        // WHY: The seed gives the account its key, and SQL Server rejects an explicit value for an identity column;
        // the key is therefore not generated on any engine.
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<Account>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    /// <summary>
    ///     Ends the first read of a resume operation with a serialization failure, as a deadlock with a concurrent
    ///     writer does under serializable isolation.
    /// </summary>
    private sealed class FirstOperationLookupFailure : DbCommandInterceptor
    {
        internal bool Failed { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Failed
                && command.CommandText.Contains("ScimResumeOperations", StringComparison.Ordinal))
            {
                Failed = true;
                throw new SerializationFailure();
            }

            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }

        private sealed class SerializationFailure : DbException
        {
            public override string SqlState => "40001";
        }
    }

    private sealed class Account
    {
        public int Id { get; init; }
        public long Revision { get; set; }
    }

    private sealed class Projection : IScimRecoveryArea<Db>
    {
        public string Area => "projection";

        public Task<bool> CanManageAsync(
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        ) => Task.FromResult(scope.ActorId == "admin");

        public async Task<ScimResumeAnalysis> InspectAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        )
        {
            var revision = await db
                .Accounts
                .AsNoTracking()
                .Select(account => account.Revision)
                .SingleAsync(cancellationToken);

            return new ScimResumeAnalysis(
                revision,
                revision,
                "birth",
                "v2",
                ["reconcile"],
                [],
                ["app"],
                ["active"],
                true);
        }

        public async Task<ScimResumeResult> ApplyAsync(
            Db db,
            ScimProvisioningScope scope,
            Guid operationId,
            ScimResumeTarget target,
            ScimResumeAnalysis current,
            ScimResumeResult? pending,
            CancellationToken cancellationToken
        )
        {
            var row = await db.Accounts.SingleAsync(cancellationToken);
            row.Revision++;

            return new ScimResumeResult(
                ScimResumeState.Confirmed,
                operationId,
                "birth",
                row.Revision,
                row.Revision,
                Guid.NewGuid());
        }
    }
}
