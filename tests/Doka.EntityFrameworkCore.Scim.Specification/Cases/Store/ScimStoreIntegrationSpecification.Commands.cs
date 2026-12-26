using Microsoft.EntityFrameworkCore.Update;
using Microsoft.EntityFrameworkCore.Update.Internal;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimStoreIntegrationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_ApprovedRowsInSingleCommandBatches_WritesThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var keys = await SeedGenerationsAsync(database, connection, 2, cancellationToken);
        await using var db = CreateSingleCommandBatches(database, connection);

        // Act
        await SaveApprovedRevisionAsync(db, 2, cancellationToken);

        // Assert
        var revisions = await RevisionsAsync(database, connection, keys, cancellationToken);
        Assert.Equal([2L, 2L], revisions);
    }

    [Theory]
    [DatabaseLines("current")]
    [DatabaseLines("original")]
    [DatabaseLines("modified")]
    [DatabaseLines("unchanged")]
    public async Task SaveChanges_ApprovedRowChangedBetweenBatches_RejectsAndWritesNothing(
        int databaseLevel,
        int efLevel,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var keys = await SeedGenerationsAsync(database, connection, 2, cancellationToken);
        var between = new FirstSaveCommand(context => Change(context, change));
        await using var db = CreateSingleCommandBatches(database, connection, between);

        // Act
        var error = await Record.ExceptionAsync(() => SaveApprovedRevisionAsync(db, 2, cancellationToken));

        // Assert
        Assert.True(between.Ran);
        Assert.IsType<InvalidOperationException>(error);
        var revisions = await RevisionsAsync(database, connection, keys, cancellationToken);
        Assert.Equal([1L, 1L], revisions);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_RetriedAttemptWithoutAnApprovedRow_RejectsAndWritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var keys = await SeedGenerationsAsync(database, connection, 2, cancellationToken);
        var failure = new FirstSaveCommand(context =>
        {
            Change(context, "unchanged", all: false);
            throw new TransientSaveFailure();
        });

        await using var db = CreateSingleCommandBatches(database, connection, failure, retryOnce: true);

        // Act
        var error = await Record.ExceptionAsync(() => SaveApprovedRevisionAsync(
            db,
            2,
            cancellationToken,
            transaction: false));

        // Assert
        Assert.True(failure.Ran);
        Assert.IsType<InvalidOperationException>(error);
        var revisions = await RevisionsAsync(database, connection, keys, cancellationToken);
        Assert.Equal([1L, 1L], revisions);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_SecondSaveAfterAFailedSave_ChecksTheWriteSetAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var keys = await SeedGenerationsAsync(database, connection, 2, cancellationToken);
        var failure = new FirstSaveCommand(_ => throw new TransientSaveFailure());
        await using var db = CreateSingleCommandBatches(database, connection, failure);

        // Act
        var error = await Record.ExceptionAsync(() => SaveApprovedRevisionAsync(
            db,
            2,
            cancellationToken,
            retry: context => Change(context, "unchanged", all: false)));

        // Assert
        Assert.True(failure.Ran);
        Assert.IsType<InvalidOperationException>(error);
        var revisions = await RevisionsAsync(database, connection, keys, cancellationToken);
        Assert.Equal([1L, 1L], revisions);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_NestedSaveWithAnUnapprovedRow_RejectsAndWritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var keys = await SeedGenerationsAsync(database, connection, 2, cancellationToken);
        var extra = GenerationKey(2);
        var nested = new FirstSaveCommand(context =>
        {
            context.Add(new ScimMembershipGeneration(extra) { Revision = 7 });
            context.SaveChanges();
        });

        await using var db = CreateSingleCommandBatches(database, connection, nested);

        // Act
        var error = await Record.ExceptionAsync(() => SaveApprovedRevisionAsync(db, 2, cancellationToken));

        // Assert
        Assert.True(nested.Ran);
        Assert.IsType<InvalidOperationException>(
            error is DbUpdateException { InnerException: { } inner }
                ? inner
                : error);

        var revisions = await RevisionsAsync(database, connection, keys, cancellationToken);
        Assert.Equal([1L, 1L], revisions);
        Assert.Empty(await RevisionsAsync(database, connection, [extra], cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_MoreCommands_RunsTheSameNumberOfCompleteChecks(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        await SeedGenerationsAsync(database, connection, 12, cancellationToken);
        await using var small = CreateSingleCommandBatches(database, connection);
        await using var large = CreateSingleCommandBatches(database, connection);

        // Act
        var few = await CountCompleteChecksAsync(small, 2, cancellationToken);
        var many = await CountCompleteChecksAsync(large, 12, cancellationToken);

        // Assert
        Assert.Equal(few, many);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChanges_ReplacedBatchPreparer_RejectsAndWritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = OpenConnection(database);
        var keys = await SeedGenerationsAsync(database, connection, 2, cancellationToken);

        // WHY: EF Core throws once a process caches twenty internal service providers, and only this case needs this
        // configuration.
        var options = HostBuilder<HostContext>(database, connection)
            .UseScimStore("A")
            .ReplaceService<ICommandBatchPreparer, UncheckedBatches>()
            .EnableServiceProviderCaching(false);

        await using var db = new HostContext(options.Options);

        // Act
        var error = await Record.ExceptionAsync(() => SaveApprovedRevisionAsync(db, 2, cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);

        var revisions = await RevisionsAsync(database, connection, keys, cancellationToken);
        Assert.Equal([1L, 1L], revisions);
    }

    private static string GenerationKey(
        int index
    ) => ScimJournalInventory.Key(new ScimProvisioningScope("tenant", $"source-{index}", "writer"));

    private static async Task<string[]> SeedGenerationsAsync(
        ScimTestDatabase database,
        DbConnection connection,
        int count,
        CancellationToken cancellationToken
    )
    {
        var keys = Enumerable
            .Range(0, count)
            .Select(GenerationKey)
            .ToArray();

        await using var setup = Create(database, connection, "A");
        await setup.Database.EnsureCreatedAsync(cancellationToken);
        var session = setup.GetService<ScimCreateSession>();
        await ClaimAsync(
            setup,
            () =>
            {
                foreach (var key in keys)
                {
                    session.Approve(setup.Add(new ScimMembershipGeneration(key) { Revision = 1 }));
                }
            },
            rollback: false,
            cancellationToken);

        return keys;
    }

    private static async Task<long[]> RevisionsAsync(
        ScimTestDatabase database,
        DbConnection connection,
        IReadOnlyCollection<string> keys,
        CancellationToken cancellationToken
    )
    {
        await using var check = Create(database, connection, "A");

        return await check
            .Set<ScimMembershipGeneration>()
            .AsNoTracking()
            .Where(row => keys.Contains(row.InventoryDigest))
            .OrderBy(row => row.InventoryDigest)
            .Select(row => row.Revision)
            .ToArrayAsync(cancellationToken);
    }

    private static HostContext CreateSingleCommandBatches(
        ScimTestDatabase database,
        DbConnection connection,
        IInterceptor? host = null,
        bool retryOnce = false
    )
    {
        var options = HostBuilder<HostContext>(database, connection);

        // WHY: EF Core keys an options extension by its runtime type, so the provider extension is replaced in place.
        var relational = RelationalOptionsExtension
            .Extract(options.Options)
            .WithMaxBatchSize(1);

        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(relational);
        options.UseScimStore("A");
        if (host is not null)
        {
            options.AddInterceptors(host);
        }

        if (retryOnce)
        {
            // WHY: As in ScimRetryingExecutionStrategy.Use, SQL Server takes the strategy as an option of its
            // provider extension, so its compatibility levels need no further internal service providers.
            if (ScimRetryingExecutionStrategy.SetsStrategyAsOption(options))
            {
                ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                    RelationalOptionsExtension
                        .Extract(options.Options)
                        .WithExecutionStrategyFactory(dependencies => new RetryOnce(dependencies)));
            }
            else
            {
                options.ReplaceService<IExecutionStrategyFactory, RetryOnceStrategies>();
            }
        }

        return new HostContext(options.Options);
    }

    private static async Task SaveApprovedRevisionAsync(
        HostContext db,
        long revision,
        CancellationToken cancellationToken,
        bool transaction = true,
        Action<DbContext>? retry = null
    )
    {
        var session = db.GetService<ScimCreateSession>();
        session.Start();
        try
        {
            await using var scope = transaction
                ? await db.Database.BeginTransactionAsync(cancellationToken)
                : null;

            if (scope is not null)
            {
                session.Bind(scope);
            }

            var rows = await db
                .Set<ScimMembershipGeneration>()
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                row.Revision = revision;
                session.Approve(db.Entry(row));
            }

            session.AllowSave();
            try
            {
                await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            }
            catch (DbUpdateException) when (retry is not null)
            {
                retry(db);
                await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            }

            session.AllowTransactionEnd();
            if (scope is not null)
            {
                await scope.CommitAsync(cancellationToken);
            }
        }
        finally
        {
            session.Finish();
        }
    }

    private static async Task<int> CountCompleteChecksAsync(
        HostContext db,
        int rows,
        CancellationToken cancellationToken
    )
    {
        var session = db.GetService<ScimCreateSession>();
        session.Start();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            session.Bind(transaction);
            var tracked = await db
                .Set<ScimMembershipGeneration>()
                .OrderBy(row => row.InventoryDigest)
                .Take(rows)
                .ToListAsync(cancellationToken);

            foreach (var row in tracked)
            {
                row.Revision++;
                session.Approve(db.Entry(row));
            }

            // WHY: A complete check detects the changes of every tracked entry; a batch check reads only its entries.
            var complete = 0;
            db.ChangeTracker.DetectingAllChanges += (_, _) => complete++;
            session.AllowSave();
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            session.AllowTransactionEnd();
            await transaction.RollbackAsync(cancellationToken);

            return complete;
        }
        finally
        {
            session.Finish();
        }
    }

    private static void Change(
        DbContext context,
        string change,
        bool all = true
    )
    {
        var entries = context
            .ChangeTracker
            .Entries<ScimMembershipGeneration>()
            .OrderBy(entry => entry.Entity.InventoryDigest, StringComparer.Ordinal)
            .Skip(
                all
                    ? 0
                    : 1)
            .ToArray();

        foreach (var entry in entries)
        {
            var revision = entry.Property(nameof(ScimMembershipGeneration.Revision));
            switch (change)
            {
                case "current":
                    entry.Entity.Revision = 99;
                    break;
                case "original":
                    revision.OriginalValue = 42L;
                    break;
                case "modified":
                    revision.IsModified = false;
                    break;
                case "unchanged":
                    entry.State = EntityState.Unchanged;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(change), change, null);
            }
        }
    }

    private sealed class FirstSaveCommand : DbCommandInterceptor
    {
        private readonly Action<DbContext> _action;

        public FirstSaveCommand(
            Action<DbContext> action
        )
        {
            _action = action;
        }

        public bool Ran { get; private set; }

        // WHY: The batch of this command already holds its values, so the action affects only later batches.
        public override DbCommand CommandCreated(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (eventData.CommandSource == CommandSource.SaveChanges
                && !Ran)
            {
                Ran = true;
                _action(Assert.IsType<DbContext>(eventData.Context, exactMatch: false));
            }

            return result;
        }
    }

    private sealed class TransientSaveFailure : Exception
    {
        public TransientSaveFailure() : base("The first save attempt failed.") { }
    }

    [UsedImplicitly]
    private sealed class RetryOnceStrategies : RelationalExecutionStrategyFactory
    {
        public RetryOnceStrategies(
            ExecutionStrategyDependencies dependencies
        ) : base(dependencies) { }

        protected override IExecutionStrategy CreateDefaultStrategy(
            ExecutionStrategyDependencies dependencies
        ) => new RetryOnce(dependencies);
    }

    private sealed class RetryOnce : ExecutionStrategy
    {
        public RetryOnce(
            ExecutionStrategyDependencies dependencies
        ) : base(dependencies, 1, TimeSpan.Zero) { }

        protected override bool ShouldRetryOn(
            Exception exception
        ) => CallOnWrappedException(exception, error => error is TransientSaveFailure);
    }

    // WHY: The plain EF Core preparer stands in for a host save path that would bypass the Graph batch checks.
#pragma warning disable EF1001
    [UsedImplicitly]
    private sealed class UncheckedBatches : CommandBatchPreparer
    {
        public UncheckedBatches(
            CommandBatchPreparerDependencies dependencies
        ) : base(dependencies) { }
    }
#pragma warning restore EF1001
}
