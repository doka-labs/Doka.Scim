using Doka.Scim.Protocol.Importing;
using Doka.Tabular;
using Doka.Tabular.Csv;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A complete run of an extra source that would clear one field on too many of its carriers writes nothing.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteFileWithoutAFieldAndWithOneFaultyRecord_WritesNothingAndReportsBlocked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        await CarriersAsync(lab, 100, cancellationToken);
        var before = await StateAsync(lab, cancellationToken);
        var records = Enumerable
            .Range(1, 100)
            .Select(index => "{\"number\":\"e-" + index + "\"}")
            .Append("""{"cost":"C-9"}""")

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        // Act
        var report = await CompleteAsync(lab, cancellationToken, records);

        // Assert
        Assert.True(report.Blocked);
        Assert.Equal(
            [new ScimFieldRemoval(ScimSourceSyncKind.User, "locale", 100, 100) { Exceeded = true }],
            report.FieldRemovals);

        Assert.Equal(before, await StateAsync(lab, cancellationToken));
    }

    [Theory]
    [DatabaseLines(20, false)]
    [DatabaseLines(21, true)]
    public async Task RunAsync_PlannedRemovalsAtAndAboveTheShare_BlocksOnlyAboveIt(
        int databaseLevel,
        int efLevel,
        int planned,
        bool blocked
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        await CarriersAsync(lab, 100, cancellationToken);

        // Act
        var report = await CompleteAsync(lab, cancellationToken, WithoutLocale(100, planned, 10));

        // Assert
        Assert.Equal(blocked, report.Blocked);
        Assert.Equal(
            [new ScimFieldRemoval(ScimSourceSyncKind.User, "locale", planned, 100) { Exceeded = blocked }],
            report.FieldRemovals);

        Assert.Equal(
            blocked
                ? 0
                : 10,
            report.Results.Count(result => result.Outcome == ScimSourceSyncOutcome.Cleared));
    }

    [Theory]
    [DatabaseLines(9, true)]
    [DatabaseLines(10, true)]
    [DatabaseLines(11, false)]
    public async Task RunAsync_CarriersAroundTheMinimum_BlocksFromTheMinimum(
        int databaseLevel,
        int efLevel,
        int minimum,
        bool blocked
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        await CarriersAsync(lab, 10, cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Shared(fieldMinimum: minimum),
            Records(WithoutLocale(10, 10, 0)),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(blocked, report.Blocked);
        Assert.Equal(
            blocked,
            Assert.Single(report.FieldRemovals)
                .Exceeded);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ReleaseOfTheBlockedPlan_ClearsThatPlanOnly(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        await CarriersAsync(lab, 5, cancellationToken);
        var definition = Shared(fieldMinimum: 5);
        var file = Records(WithoutLocale(5, 3, 0));
        var blocked = await lab.RunAsync(definition, file, ScimSourceSyncMode.Complete, cancellationToken);
        var release = new ScimFieldRemovalRelease(blocked.PlanDigest, blocked.FieldRemovals);
        var before = await StateAsync(lab, cancellationToken);

        // Act
        var changed = await lab.RunAsync(
            definition,
            Records(WithoutLocale(5, 4, 0)),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            release: release);

        var untouched = await StateAsync(lab, cancellationToken);
        var released = await lab.RunAsync(
            definition,
            file,
            ScimSourceSyncMode.Complete,
            cancellationToken,
            release: release);

        // Assert
        Assert.Equal((true, true, false), (blocked.Blocked, changed.Blocked, released.Blocked));
        Assert.NotEqual(blocked.PlanDigest, changed.PlanDigest);
        Assert.Equal(blocked.PlanDigest, released.PlanDigest);
        Assert.Equal(before, untouched);
        Assert.Equal(3, released.Results.Count(result => result.Outcome == ScimSourceSyncOutcome.Updated));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ReleaseWithoutOneExceededField_StaysBlocked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(lab, """{"number":"e-1","locale":"de-DE","cost":"C-1"}""", cancellationToken);
        var definition = Shared(fieldMinimum: 1);
        var file = Records("""{"number":"e-1"}""");
        var blocked = await lab.RunAsync(definition, file, ScimSourceSyncMode.Complete, cancellationToken);
        var release = new ScimFieldRemovalRelease(
            blocked.PlanDigest,
            blocked.FieldRemovals.Where(removal => removal.Field == "locale"));

        // Act
        var report = await lab.RunAsync(
            definition,
            file,
            ScimSourceSyncMode.Complete,
            cancellationToken,
            release: release);

        // Assert
        Assert.True(report.Blocked);
        Assert.Equal(2, report.FieldRemovals.Length);
        Assert.Equal("de-DE", Text(await GetAsync(lab, ScimFileLab.UserType, id, cancellationToken), "locale"));
    }

    [Theory]
    [DatabaseLines("""{"number":"e-1"}""", true, 1)]
    [DatabaseLines("""{"number":"e-1","emails":null}""", true, 1)]
    [DatabaseLines("""{"number":"e-1","emails":[]}""", true, 1)]
    [DatabaseLines("""{"number":"e-1","emails":[{"type":"work","value":"new@example"}]}""", true, 1)]
    [DatabaseLines("""{"number":"e-1"}""", false, 0)]
    [DatabaseLines("""{"number":"e-1","emails":null}""", false, 0)]
    [DatabaseLines("""{"number":"e-1","emails":[]}""", false, 0)]
    public async Task RunAsync_RecordWithoutAnEmailType_CountsTheResourceOnceAndOnlyForACompleteFile(
        int databaseLevel,
        int efLevel,
        string record,
        bool complete,
        int planned
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(
            lab,
            """{"number":"e-1","emails":[{"type":"work","value":"w@example"},{"type":"secret","value":"s@example"}]}""",
            cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Shared(),
            Records(record),
            complete
                ? ScimSourceSyncMode.Complete
                : ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal(planned, report.FieldRemovals.Sum(removal => removal.Planned));
        Assert.All(report.FieldRemovals, removal => Assert.Equal(("emails", 1), (removal.Field, removal.Carriers)));

        Assert.DoesNotContain("secret", JsonSerializer.Serialize(report), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CsvFileWithoutAnAgreedColumn_ReadsNoRecordAndClearsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        await CarriersAsync(lab, 1, cancellationToken);
        using var stream = new MemoryStream("e-1"u8.ToArray());
        var users = await ScimCsvSource.ReadAsync(
            new CsvFormat(new CsvFormatOptions()),
            stream,
            TabularMap
                .For<CsvLocale>()
                .Column(row => row.Number, index: 0)
                .Column(row => row.Locale, index: 1)
                .Build(),
            row => JsonSerializer.SerializeToElement(
                new
                {
                    number = row.Number,
                    locale = row.Locale,
                }),
            cancellationToken);

        var before = await StateAsync(lab, cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Shared(),

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            Snapshot(users.Rows.ToArray()) with { UnreadUsers = users.Unread },
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Empty(users.Rows);
        var result = Assert.Single(report.Results);
        Assert.Equal(
            (ScimSourceSyncOutcome.Unreadable, "tabular.schema.missingColumn"),
            (result.Outcome, result.ErrorCode));

        Assert.True(report.UserRemovalsWithheld);
        Assert.Empty(report.FieldRemovals);
        Assert.Equal(before, await StateAsync(lab, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_OwnMembersWereDeleted_CountsNoCarrierForTheirField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var user = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ClientGroupAsync(lab, "g-1", string.Empty, cancellationToken);
        await RunGroupAsync(lab, """{"id":"g-1","members":["e-1"]}""", ScimSourceSyncMode.Changes, cancellationToken);

        await lab.DeleteUserAsync(user, cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Shared(),
            Snapshot([], Parsed(["""{"id":"g-1"}"""])),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Empty(report.FieldRemovals);
    }

    /// <summary>
    ///     Lists the records of the carriers, of which the last ones are missing from the file and others lack the
    ///     locale.
    /// </summary>
    private static string[] WithoutLocale(
        int count,
        int planned,
        int missing
    ) => Enumerable
        .Range(1, count - missing)
        .Select(index => "{\"number\":\"e-"
            + index
            + "\""
            + (index <= planned - missing
                ? "}"
                : ",\"locale\":\"de-DE\"}"))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Creates users as a SCIM client and gives each the locale of the extra file.</summary>
    private static async Task CarriersAsync(
        ScimFileLab lab,
        int count,
        CancellationToken cancellationToken
    )
    {
        for (var index = 1; index <= count; index++)
        {
            await ClientUserAsync(lab, "e-" + index, string.Empty, cancellationToken);
        }

        await lab.RunAsync(
            Shared(),
            Records(
                Enumerable
                    .Range(1, count)
                    .Select(index => "{\"number\":\"e-" + index + "\",\"locale\":\"de-DE\"}")

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            ScimSourceSyncMode.Changes,
            cancellationToken);
    }

    /// <summary>Reads what a blocked run must leave alone: revisions, origins and the rows of every table.</summary>
    private static async Task<string> StateAsync(
        ScimFileLab lab,
        CancellationToken cancellationToken
    )
    {
        var resources = await ReadAsync(lab, null, cancellationToken);
        List<string> state = [];
        foreach (var resource in resources)
        {
            var origins = await lab.OriginsAsync(resource.ResourceId, cancellationToken);
            state.Add(resource + ":" + string.Join(',', origins));
        }

        state.Add(await lab.CountRowsAsync(cancellationToken));

        return string.Join('\n', state);
    }

    // WHY: The tabular reader creates the rows of the source file through the column map.
    [UsedImplicitly]
    private sealed record CsvLocale(
        string Number,
        string Locale
    );
}
