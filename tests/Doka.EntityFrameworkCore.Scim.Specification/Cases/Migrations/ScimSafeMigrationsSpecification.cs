using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Design;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A host adds the SCIM store with migrations of the optional SafeMigrations packages. The cases scaffold the real
/// model, compile the generated sources and apply them.
/// </summary>
public abstract class ScimSafeMigrationsSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "client");

    protected ScimSafeMigrationsSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task FindDesignServices_PackageReference_RegistersTheScaffolder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateFreshAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        // Act
        var services = ScimMigrationLab.FindDesignServices(typeof(TServer).Assembly, database.ProviderName);

        // Assert
        Assert.True(typeof(IDesignTimeServices).IsAssignableFrom(services));
        Assert.StartsWith(
            "Doka.EntityFrameworkCore.SafeMigrations",
            services.Assembly.GetName().Name,
            StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task Scaffold_UnchangedModel_ProducesNoOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        var lab = CreateLab(database);
        var store = lab.Scaffold(ScimMigrationStage.Store, "Store");

        // Act
        var unchanged = lab.Scaffold(ScimMigrationStage.Store, "Unchanged", store);

        // Assert
        await using var context = lab.CreateContext(ScimMigrationStage.Store, unchanged);
        var migration = unchanged.Last(context);
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Theory]
    [DatabaseLines]
    public async Task Migrate_PopulatedHost_AddsTheStoreAndKeepsTheData(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        var lab = CreateLab(database);
        var host = await PopulateHostAsync(lab, cancellationToken);
        var store = lab.Scaffold(ScimMigrationStage.Store, "Store", host);
        var preflight = await lab.AnalyzePendingAsync(store, cancellationToken);

        // Act
        await lab.MigrateAsync(store, cancellationToken);
        var userId = await CreateUserAsync(lab, store, cancellationToken);
        var change = lab.Scaffold(ScimMigrationStage.HostChange, "HostChange", store);
        await lab.MigrateAsync(change, cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.All(preflight.Assessments, assessment => Assert.Equal(SafeMigrationAction.Apply, assessment.Action));
        await using var context = lab.CreateContext(ScimMigrationStage.HostChange, change);
        Assert.Equal(change.Ids, await context.Database.GetAppliedMigrationsAsync(cancellationToken));
        Assert.False(context.Database.HasPendingModelChanges());
        var account = await context
            .Set<ScimMigrationAccount>()
            .SingleAsync(cancellationToken);

        Assert.Equal((1, "existing", null), (account.Id, account.Name, account.Department));
        var user = await context
            .Set<ScimResourceRecord>()
            .SingleAsync(cancellationToken);

        Assert.Equal(userId, user.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task Execute_AppliedStoreAgain_ChangesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        var lab = CreateLab(database);
        var store = lab.Scaffold(ScimMigrationStage.Store, "Store");
        await lab.MigrateAsync(store, cancellationToken);
        var userId = await CreateUserAsync(lab, store, cancellationToken);
        await using var context = lab.CreateContext(ScimMigrationStage.Store, store);
        var operations = store.LastOperations(context);

        // Act
        var before = await ScimMigrationLab.AnalyzeAsync(context, operations, cancellationToken);
        await ScimMigrationLab.ExecuteAsync(context, operations, cancellationToken);
        var after = await ScimMigrationLab.AnalyzeAsync(context, operations, cancellationToken);

        // Assert
        foreach (var report in new[] { before, after })
        {
            Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
            Assert.Equal(operations.Length, report.Assessments.Count);
            Assert.All(
                report.Assessments,
                assessment => Assert.Equal(
                    (SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp),
                    (assessment.ObservedState, assessment.Action)));
        }

        var user = await context
            .Set<ScimResourceRecord>()
            .SingleAsync(cancellationToken);

        Assert.Equal(userId, user.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task Execute_IndexWithOtherColumn_IsRejected(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        var lab = CreateLab(database);
        var store = lab.Scaffold(ScimMigrationStage.Store, "Store");
        await lab.MigrateAsync(store, cancellationToken);
        await using var context = lab.CreateContext(ScimMigrationStage.Store, store);
        var operations = store.LastOperations(context);
        var index = operations
            .OfType<SafeMigrationOperation>()
            .Select(operation => operation.Intent)
            .OfType<EnsureIndexIntent>()
            .Select(intent => intent.Definition)
            .First(definition => definition is { Keys.Count: > 1, Unique: false, Filter: null });

        await ReplaceIndexAsync(database, index, cancellationToken);

        // Act
        var report = await ScimMigrationLab.AnalyzeAsync(context, operations, cancellationToken);
        var rejection = await Record.ExceptionAsync(() => ScimMigrationLab.ExecuteAsync(
            context,
            operations,
            cancellationToken));

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        var different = Assert.Single(
            report.Assessments,
            assessment => assessment.ObservedState != SafeMigrationObservedState.Matching);

        Assert.Equal(index.Name, different.ObjectName);
        Assert.Equal(
            (SafeMigrationObservedState.Different, SafeMigrationAction.RejectDifferent),
            (different.ObservedState, different.Action));

        AssertRejected(rejection, index.Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task Migrate_ForeignTableWithScimName_IsRejectedUntilItIsRemoved(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        const string conflict = ScimMigrationLab.Prefix + "ScimResources";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        var lab = CreateLab(database);
        var host = await PopulateHostAsync(lab, cancellationToken);
        var store = lab.Scaffold(ScimMigrationStage.Store, "Store", host);
        await ExecuteSqlAsync(
            database,
            $"CREATE TABLE {database.QuoteIdentifier(conflict)} ({database.QuoteIdentifier("Other")} INT NOT NULL)",
            cancellationToken);

        var tables = await database.ListTablesAsync(cancellationToken);

        // Act
        var report = await lab.AnalyzePendingAsync(store, cancellationToken);
        var rejection = await Record.ExceptionAsync(() => lab.MigrateAsync(store, cancellationToken));

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        AssertRejected(rejection, conflict);
        var remaining = await database.ListTablesAsync(cancellationToken);
        Assert.Empty(tables.Except(remaining));

        // WHY: MariaDB and MySQL commit each CREATE TABLE at once, so tables created before the conflict stay.
        if (database.Engine is not ("mariadb" or "mysql"))
        {
            Assert.Equal(tables.Count, remaining.Count);
        }

        await using var context = lab.CreateContext(ScimMigrationStage.Host, host);
        Assert.Equal(host.Ids, await context.Database.GetAppliedMigrationsAsync(cancellationToken));
        Assert.Equal(
            "existing",
            await context
                .Set<ScimMigrationAccount>()
                .Select(row => row.Name)
                .SingleAsync(cancellationToken));
        await ExecuteSqlAsync(database, $"DROP TABLE {database.QuoteIdentifier(conflict)}", cancellationToken);
        await lab.MigrateAsync(store, cancellationToken);
        await using var completed = lab.CreateContext(ScimMigrationStage.Store, store);
        Assert.Equal(store.Ids, await completed.Database.GetAppliedMigrationsAsync(cancellationToken));
        Assert.NotEmpty(await CreateUserAsync(lab, store, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Migrate_BackToTheHost_RemovesOnlyTheStore(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateFreshAsync(databaseLevel, efLevel, cancellationToken);
        var lab = CreateLab(database);
        var host = await PopulateHostAsync(lab, cancellationToken);
        var tables = await database.ListTablesAsync(cancellationToken);
        var store = lab.Scaffold(ScimMigrationStage.Store, "Store", host);
        await lab.MigrateAsync(store, cancellationToken);

        // Act
        await lab.MigrateAsync(store, cancellationToken, host.Ids[0]);

        // Assert
        Assert.Equal(tables.Order(), (await database.ListTablesAsync(cancellationToken)).Order());
        await using var context = lab.CreateContext(ScimMigrationStage.Host, host);
        Assert.Equal(1, await context.Set<ScimMigrationAccount>().CountAsync(cancellationToken));
    }

    private static ScimMigrationLab CreateLab(
        ScimTestDatabase database
    ) => new(database, typeof(TServer).Assembly);

    private static async Task<ScimMigrationChain> PopulateHostAsync(
        ScimMigrationLab lab,
        CancellationToken cancellationToken
    )
    {
        var host = lab.Scaffold(ScimMigrationStage.Host, "Host");
        await lab.MigrateAsync(host, cancellationToken);
        await using var context = lab.CreateContext(ScimMigrationStage.Host, host);
        context.Add(new ScimMigrationAccount { Id = 1, Name = "existing" });
        await context.SaveChangesAsync(cancellationToken);

        return host;
    }

    private static async Task<string> CreateUserAsync(
        ScimMigrationLab lab,
        ScimMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = lab.CreateContext(chain.Stage, chain);
        var store = new EfScimStore<DbContext>(context, new ScimUserNamePreparation(), TimeProvider.System, []);
        var user = await store.CreateUserAsync(s_scope, new ScimUserCreate("member"), cancellationToken);

        return user.Id;
    }

    private static async Task ReplaceIndexAsync(
        ScimTestDatabase database,
        ExpectedIndexDefinition index,
        CancellationToken cancellationToken
    )
    {
        var name = database.QuoteIdentifier(index.Name);
        var table = database.QuoteIdentifier(index.Table);
        var column = database.QuoteIdentifier(Assert.IsType<string>(index.Keys[^1].Column));
        var owner = database.Engine is "sqlserver" or "mariadb" or "mysql"
            ? $" ON {table}"
            : string.Empty;

        await ExecuteSqlAsync(database, $"DROP INDEX {name}{owner}", cancellationToken);
        await ExecuteSqlAsync(database, $"CREATE INDEX {name} ON {table} ({column})", cancellationToken);
    }

    private static async Task ExecuteSqlAsync(
        ScimTestDatabase database,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AssertRejected(
        Exception? rejection,
        string name
    )
    {
        // WHY: The adapters raise different exception types; the code and the named object are their common contract.
        Assert.NotNull(rejection);
        Assert.Contains("doka_sm_", rejection.Message, StringComparison.Ordinal);
        Assert.Contains(name, rejection.Message, StringComparison.Ordinal);
    }
}
