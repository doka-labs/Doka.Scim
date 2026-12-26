using Doka.Scim.Protocol.Importing;
using Doka.Tabular;
using Doka.Tabular.Csv;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CsvFileWithARejectedRecord_CreatesTheReadableUsersAndWithholdsRemovals(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot([User(1, "0999", "old")]), ScimSourceSyncMode.Complete, cancellationToken);
        var users = await ReadCsvAsync(
            "1001,anna,true\n1002,ben,maybe\n1003,cleo,false",
            ImportStrategy.Partial,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            Snapshot(users.Rows.ToArray()) with { UnreadUsers = users.Unread },
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([new ScimUnreadRecord(2, "tabular.conversion.invalidFormat")], users.Unread);
        Assert.Equal(
            [
                (2L, ScimSourceSyncOutcome.Unreadable),
                (1L, ScimSourceSyncOutcome.Created),
                (3L, ScimSourceSyncOutcome.Created),
            ],
            Rows(report));

        Assert.Equal("tabular.conversion.invalidFormat", report.Results[0].ErrorCode);

        Assert.True(report.UserRemovalsWithheld);
        var cleo = await GetAsync(lab, ScimIdentityResourceTypes.User, Id(report, 3), cancellationToken);
        Assert.False(
            cleo
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(3, (await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken)).Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_StrictCsvFileWithARejectedRecord_WritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot([User(1, "0999", "old")]), ScimSourceSyncMode.Complete, cancellationToken);
        var before = await ReadAsync(lab, null, cancellationToken);
        var users = await ReadCsvAsync(
            "1001,anna,true\n1002,ben,maybe\n1003,cleo,false",
            ImportStrategy.Strict,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            Snapshot(users.Rows.ToArray()) with { UnreadUsers = users.Unread },
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            [
                (2L, ScimSourceSyncOutcome.Unreadable, "tabular.conversion.invalidFormat"),
                (null, ScimSourceSyncOutcome.Unreadable, ScimUnreadRecord.Withheld),
            ],
            report
                .Results
                .Select(result => (result.Position, result.Outcome, result.ErrorCode))
                .ToArray());

        Assert.True(report.UserRemovalsWithheld);
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CsvFileWithTheRecordsOfTheJsonFile_ReportsEveryRecordUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var json = ScimSourceRow.ReadJsonArray(
            """
                [{"number":"1001","login":"anna","given":"Given 1001","active":true},
                {"number":"1002","login":"ben","given":"Given 1002","active":false}]
                """u8.ToArray());

        var fromJson = await RunAsync(
            lab,
            new ScimSourceSnapshot(json, []),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        var stored = await ReadAsync(lab, null, cancellationToken);
        var csv = await ReadCsvAsync("1001,anna,true\n1002,ben,false\n", ImportStrategy.Strict, cancellationToken);

        // Act
        var fromCsv = await RunAsync(
            lab,
            new ScimSourceSnapshot(csv.Rows, []),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created), (2L, ScimSourceSyncOutcome.Created)], Rows(fromJson));

        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged), (2L, ScimSourceSyncOutcome.Unchanged)], Rows(fromCsv));

        Assert.Empty(Removals(fromCsv));
        Assert.Equal(stored, await ReadAsync(lab, null, cancellationToken));
    }

    private static TabularMap<CsvUser> CsvUserMap() => TabularMap
        .For<CsvUser>()
        .Column(row => row.Number, index: 0)
        .Column(row => row.Login, index: 1)
        .Column(row => row.Active, index: 2)
        .Build();

    private static JsonElement CsvFields(
        CsvUser row
    ) => JsonSerializer.SerializeToElement(
        new
        {
            number = row.Number,
            login = row.Login,
            given = "Given " + row.Number,
            active = row.Active,
        });

    /// <summary>Reads User records of number, login and active from the CSV text with the error strategy.</summary>
    private static async Task<ScimCsvSourceRows> ReadCsvAsync(
        string csv,
        ImportStrategy strategy,
        CancellationToken cancellationToken
    )
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));

        return await ScimCsvSource.ReadAsync(
            new CsvFormat(new CsvFormatOptions { Import = new CsvImportOptions { Strategy = strategy } }),
            stream,
            CsvUserMap(),
            CsvFields,
            cancellationToken);
    }

    // WHY: The tabular reader creates the rows of the source file through the column map.
    [UsedImplicitly]
    private sealed record CsvUser(
        string Number,
        string Login,
        bool Active
    );
}
