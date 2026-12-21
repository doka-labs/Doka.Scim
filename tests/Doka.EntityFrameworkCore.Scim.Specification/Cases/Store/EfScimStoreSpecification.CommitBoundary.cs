namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateGroupAsync_CommitConflict_Returns503WithAnUnknownOutcome(
        int databaseLevel,
        int efLevel,
        bool afterCommit
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        Assert.SkipWhen(
            rig.Database.Engine == "postgres" && !afterCommit,
            "PostgreSQL proves a rollback at the commit of a creation and repeats it.");

        await using var writer = ConflictingWriter(rig, afterCommit);
        var evidence = new ScimTransactionEvidence();

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(writer)
            .CreateGroupAsync(
                EfScimStoreValues.Scope.WithTransactionEvidence(evidence),
                new ScimGroupCreate("group"),
                TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(ScimTransactionOutcome.Unknown, evidence.Outcome);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateGroupAsync_SameContextAfterAnUnknownCommit_RequiresReconciliation(
        int databaseLevel,
        int efLevel,
        bool afterCommit
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        Assert.SkipWhen(
            rig.Database.Engine == "postgres" && !afterCommit,
            "PostgreSQL proves a rollback at the commit of a creation and repeats it.");

        await using var writer = ConflictingWriter(rig, afterCommit);
        _ = await Record.ExceptionAsync(() => CreateStore(writer)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("group"), TestCancellationToken));

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(writer)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("second"), TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_ConflictBeforeTheCommitOnPostgres_RecordsARolledBackOutcome(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        Assert.SkipUnless(rig.Database.Engine == "postgres", "Only PostgreSQL proves a rollback at the commit.");
        await using var writer = ConflictingWriter(rig, false);
        var evidence = new ScimTransactionEvidence();

        // Act
        _ = await Record.ExceptionAsync(() => CreateStore(writer)
            .CreateGroupAsync(
                EfScimStoreValues.Scope.WithTransactionEvidence(evidence),
                new ScimGroupCreate("group"),
                TestCancellationToken));

        // Assert
        Assert.Equal(ScimTransactionOutcome.RolledBack, evidence.Outcome);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_PersistentConflictBeforeTheCommitOnPostgres_ReportsABusyStore(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        Assert.SkipUnless(rig.Database.Engine == "postgres", "Only PostgreSQL proves a rollback at the commit.");
        await using var writer = ConflictingWriter(rig, false);

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(writer)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("group"), TestCancellationToken));

        // Assert
        var busy = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.Equal((503, "The provisioning inventory is busy."), (busy.Status, busy.Message));
    }

    [Theory]
    [DatabaseLines(true, 1)]
    [DatabaseLines(false, 0)]
    public async Task CreateGroupAsync_CommitConflict_KeepsTheGroupAndJournalOnlyWhenTheCommitHappened(
        int databaseLevel,
        int efLevel,
        bool afterCommit,
        int expected
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await using var writer = ConflictingWriter(rig, afterCommit);

        // Act
        _ = await Record.ExceptionAsync(() => CreateStore(writer)
            .CreateGroupAsync(EfScimStoreValues.Scope, new ScimGroupCreate("group"), TestCancellationToken));

        // Assert
        Assert.Equal(
            expected,
            await rig
                .Db
                .Set<ScimGroup>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            expected,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>Opens a host context whose commit fails with a conflict before or after the database commits.</summary>
    private static HostContext ConflictingWriter(
        HostRig rig,
        bool afterCommit
    ) => new(
        HostBuilder<HostContext>(rig.Database, rig.Connection)
            .UseScimStore("MyApp_")
            .AddInterceptors(new ScimCommitConflict(afterCommit))
            .Options);
}
