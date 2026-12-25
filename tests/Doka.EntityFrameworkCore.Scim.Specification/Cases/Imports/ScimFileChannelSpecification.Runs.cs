using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// How an operator follows a run: every journal entry names the run and the record that caused it, the report names
/// the operation of every write, and a failure has a code but no value of the file.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_WrittenRecords_ConnectsTheJournalWithTheRunAndTheReport(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Definition(),
            Snapshot([User(7, "1001", "anna"), User(9, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            "night-42");

        // Assert
        Assert.Equal("night-42", report.RunId);
        var journal = await lab.ReadJournalAsync(cancellationToken);
        Assert.Equal(
            [("night-42", 7L), ("night-42", 9L)],
            journal
                .Select(entry => (entry.RunId, entry.RunPosition ?? 0))
                .ToArray());

        Assert.Equal(
            journal
                .Select(entry => (entry.RunPosition, entry.ResourceId, entry.OperationId))
                .ToArray(),
            report
                .Results
                .Select(result => (result.Position, result.ResourceId ?? "", result.OperationId ?? ""))
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_SameFileAgain_ReportsNoOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var file = Snapshot([User(1, "1001", "anna")]);
        await RunAsync(lab, file, ScimSourceSyncMode.Complete, cancellationToken);

        // Act
        var report = await RunAsync(lab, file, ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        var result = Assert.Single(report.Results);
        Assert.Equal((ScimSourceSyncOutcome.Unchanged, null), (result.Outcome, result.OperationId));
        Assert.Single(await lab.ReadJournalAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RemovedUser_JournalsTheRunWithoutAPosition(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Definition(),
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            "removal-run");

        // Assert
        var removal = Assert.Single(report.Results, result => result.Position is null);
        var entry = Assert.Single(await lab.ReadJournalAsync(cancellationToken), entry => entry.RunId == "removal-run");

        Assert.Null(entry.RunPosition);
        Assert.Equal((entry.ResourceId, entry.OperationId), (removal.ResourceId, removal.OperationId));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_WriteOutsideOfARun_JournalsNoRun(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);

        // Assert
        var entry = Assert.Single(await lab.ReadJournalAsync(cancellationToken));
        Assert.Null(entry.RunId);
        Assert.Null(entry.RunPosition);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RefusedRecords_ReportsCodesWithoutAValueOfTheFile(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        const string secret = "hunter2-secret";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot(
            [
                Raw(1, "\"" + secret + "\""),
                Raw(2, $$"""{"number":"1002","login":["{{secret}}"],"active":true}"""),
                Raw(3, $$"""{"number":"1003","number":"{{secret}}","login":"cleo"}"""),
                Raw(4, $$"""{"login":"{{secret}}"}"""),
            ]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal(
            [
                (1L, ScimSourceSyncOutcome.InvalidRow, ScimErrorKeywords.InvalidSyntax),
                (2L, ScimSourceSyncOutcome.InvalidRow, ScimErrorKeywords.InvalidValue),
                (3L, ScimSourceSyncOutcome.InvalidRow, ScimErrorKeywords.InvalidValue),
                (4L, ScimSourceSyncOutcome.MissingKey, null),
            ],
            report
                .Results
                .OrderBy(result => result.Position)
                .Select(result => (result.Position ?? 0, result.Outcome, result.ErrorCode))
                .ToArray());

        Assert.DoesNotContain(secret, JsonSerializer.Serialize(report), StringComparison.Ordinal);
        Assert.Empty(await lab.ReadJournalAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ResourceDeletedBetweenTwoPagesOfTheInventory_StillRemovesEveryUnlistedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot(Users(7)), ScimSourceSyncMode.Complete, cancellationToken);
        var first = (await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken))
            .Select(user => user.ResourceId)
            .Order(StringComparer.Ordinal)
            .First();

        lab.SearchPageSize = 2;

        // WHY: The run authorizes every search twice. An empty file resolves no key, so the first two authorizations
        // belong to the first page and the third one starts the second page.
        var searches = new StrongBox<int>();
        lab.BeforeAccess = DeleteBeforeSearch(3, lab, first, searches);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            Definition(share: 1));

        // Assert
        Assert.True(searches.Value > 3);
        Assert.Equal(7, report.PlannedUserRemovals);
        Assert.Equal(6, report.Results.Count(result => result.Outcome == ScimSourceSyncOutcome.Deactivated));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RecordsWithAPassword_LeaveItOutOfLogsJournalAndReport(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        const string password = "Hunter2-Zebra-77";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var log = new TextLog();
        await using var lab = await ScimFileLab.StartAsync(
            database,
            cancellationToken,
            configureServices: services => services.AddLogging(logging => logging
                .SetMinimumLevel(LogLevel.Trace)
                .AddProvider(log)));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot(
            [
                Raw(1, $$"""{"number":"1001","login":"anna","secret":"{{password}}"}"""),
                Raw(2, $$"""{"number":"1002","login":7,"secret":"{{password}}"}"""),
            ]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            WithPassword());

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created), (2L, ScimSourceSyncOutcome.InvalidRow)], Rows(report));
        var journal = Assert.Single(await lab.ReadJournalAsync(cancellationToken));
        Assert.Contains("password", journal.ChangedAttributes, StringComparison.Ordinal);
        Assert.DoesNotContain(password, JsonSerializer.Serialize(journal), StringComparison.Ordinal);
        Assert.DoesNotContain(password, JsonSerializer.Serialize(report), StringComparison.Ordinal);
        Assert.NotEmpty(log.Lines);
        Assert.DoesNotContain(log.Lines, line => line.Contains(password, StringComparison.Ordinal));
    }

    /// <summary>The main channel with a format that also maps the password.</summary>
    private static ScimFileChannel WithPassword() => new(
        ScimFileLab.MainChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimFileLab.UserType,
                [
                    new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                    new ScimImportField(["secret"], new ScimFilterPath(null, "password", null)),
                ]),
            ["number"]),
        ScimSourceRemoval.Deactivate);

    /// <summary>Counts the authorized searches and deletes a User before the search with the given position.</summary>
    private static Func<ScimProvisioningOperation, CancellationToken, Task> DeleteBeforeSearch(
        int position,
        ScimFileLab lab,
        string id,
        StrongBox<int> searches
    ) => async (operation, _) =>
    {
        if (operation == ScimProvisioningOperation.Search
            && Interlocked.Increment(ref searches.Value) == position)
        {
            await lab.DeleteUserAsync(id, TestContext.Current.CancellationToken);
        }
    };

    /// <summary>Records the text and the exception of every logged entry.</summary>
    private sealed class TextLog : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public bool IsEnabled(
            LogLevel logLevel
        ) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Lines.Enqueue(formatter(state, exception) + exception);

        public ILogger CreateLogger(
            string categoryName
        ) => this;

        public void Dispose() { }
    }
}
