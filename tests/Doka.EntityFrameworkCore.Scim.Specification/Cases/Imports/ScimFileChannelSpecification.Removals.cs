using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_LowerRankChangingAValueOfAHigherRank_ReportsDeniedAndKeepsTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot([User(1, "1001", "anna")]), ScimSourceSyncMode.Changes, cancellationToken);
        var id = Assert.Single(await ReadAsync(lab, null, cancellationToken))
            .ResourceId;

        var lower = new ScimFileChannel(
            ScimFileLab.BlindChannel,
            Definition()
                .Users,
            ScimSourceRemoval.Deactivate);

        // Act
        var report = await lab.RunAsync(
            lower,
            Snapshot([User(1, "1001", "anna-renamed")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Denied)], Rows(report));
        Assert.Equal(
            "anna",
            (await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken))
            .GetProperty("userName")
            .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteMainSourceWithoutReadOnItsKey_KeepsTheListedUsers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var channel = new ScimFileChannel(
            ScimFileLab.BlindChannel,
            Definition()
                .Users,
            ScimSourceRemoval.Deactivate);

        var snapshot = Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]);
        await lab.RunAsync(channel, snapshot, ScimSourceSyncMode.Complete, cancellationToken);

        // Act
        var report = await lab.RunAsync(channel, snapshot, ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged), (2L, ScimSourceSyncOutcome.Unchanged)], Rows(report));
        Assert.Empty(Removals(report));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteFileWithoutAUser_DeactivatesItOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var first = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        var remaining = Snapshot([User(1, "1001", "anna")]);

        // Act
        var report = await RunAsync(lab, remaining, ScimSourceSyncMode.Complete, cancellationToken);
        var again = await RunAsync(lab, remaining, ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deactivated)], Removals(report));
        Assert.Equal(
            Id(first, 2),
            report.Results.Single(result => result.Position is null)
                .ResourceId);

        var ben = await GetAsync(lab, ScimIdentityResourceTypes.User, Id(first, 2), cancellationToken);
        Assert.False(
            ben
                .GetProperty("active")
                .GetBoolean());

        Assert.Empty(Removals(again));
        Assert.Equal(0, again.PlannedUserRemovals);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteFileWithoutAUserUnderTheDeleteRule_DeletesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var definition = Definition(ScimSourceRemoval.Delete);
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            definition);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            definition);

        // Assert
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deleted)], Removals(report));
        var stored = await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken);
        Assert.Equal(["1001"], stored.Select(resource => resource.ExternalId));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChangesFileWithoutAUser_KeepsIt(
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

        var before = await ReadAsync(lab, null, cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged)], Rows(report));
        Assert.Empty(Removals(report));
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RemovalsAboveTheSafeguard_WritesNothingAndReportsBlocked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var definition = Definition(share: 0.2, minimum: 5);
        await RunAsync(lab, Snapshot(Users(5)), ScimSourceSyncMode.Complete, cancellationToken, definition);
        var before = await ReadAsync(lab, null, cancellationToken);
        var changed = Users(3);
        changed[0] = User(1, "1001", "renamed");

        // Act
        var report = await RunAsync(lab, Snapshot(changed), ScimSourceSyncMode.Complete, cancellationToken, definition);

        // Assert
        Assert.True(report.Blocked);
        Assert.Equal(2, report.PlannedUserRemovals);
        Assert.Empty(report.Results);
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RemovalsBelowTheSafeguardMinimum_RemovesThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var definition = Definition(share: 0.2, minimum: 6);
        await RunAsync(lab, Snapshot(Users(5)), ScimSourceSyncMode.Complete, cancellationToken, definition);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot(Users(2)),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            definition);

        // Assert
        Assert.False(report.Blocked);
        Assert.Equal(
            3,
            Removals(report)
                .Count(removal => removal.Outcome == ScimSourceSyncOutcome.Deactivated));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RowWithoutKeyOrUnreadRecord_WithholdsTheRemovalsOfItsKind(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot(Users(3)), ScimSourceSyncMode.Complete, cancellationToken);
        var keyless = new ScimSourceRow(2, JsonSerializer.SerializeToElement(new { login = "nobody" }));

        // Act
        var missingKey = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "user1001"), keyless]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        var unread = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "user1001")]) with
            {
                UnreadUsers = [new ScimUnreadRecord(null, ScimUnreadRecord.Rejected)],
            },
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            [(1L, ScimSourceSyncOutcome.Unchanged), (2L, ScimSourceSyncOutcome.MissingKey)],
            Rows(missingKey)
                .OrderBy(row => row.Position));

        Assert.True(missingKey.UserRemovalsWithheld);
        Assert.True(unread.UserRemovalsWithheld);
        Assert.Empty(Removals(missingKey));
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Unreadable)], Removals(unread));
        Assert.Equal(3, (await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken)).Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_InventoryOfSeveralSearchPages_RemovesEveryUnlistedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot(Users(5)), ScimSourceSyncMode.Complete, cancellationToken);
        lab.SearchPageSize = 2;

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "user1001"), User(3, "1003", "user1003")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            Definition(share: 1));

        // Assert
        Assert.Equal(3, report.PlannedUserRemovals);
        Assert.Equal(
            [
                (ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deactivated),
                (ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deactivated),
                (ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deactivated),
            ],
            Removals(report));
    }

    [Theory]
    [DatabaseLines]
    public Task RunAsync_InventoryOfAHostThatOffersOnlyTheCursor_RemovesEveryUnlistedUser(
        int databaseLevel,
        int efLevel
    ) => RemovesAcrossPagesAsync(lab => lab.OnlyPagination = ScimPaginationMethod.Cursor, databaseLevel, efLevel);

    [Theory]
    [DatabaseLines]
    public Task RunAsync_InventoryOfAHostThatOffersOnlyTheIndex_RemovesEveryUnlistedUser(
        int databaseLevel,
        int efLevel
    ) => RemovesAcrossPagesAsync(lab => lab.OnlyPagination = ScimPaginationMethod.Offset, databaseLevel, efLevel);

    [Theory]
    [DatabaseLines]
    public Task RunAsync_InventoryUnderAnEstimatorThatCountsTooFew_RemovesEveryUnlistedUser(
        int databaseLevel,
        int efLevel
    ) => RemovesAcrossPagesAsync(lab => lab.CursorEstimator = new FixedEstimator(1), databaseLevel, efLevel);

    [Theory]
    [DatabaseLines]
    public Task RunAsync_InventoryOfAHostWithoutFilterAndSort_RemovesEveryUnlistedUser(
        int databaseLevel,
        int efLevel
    ) => RemovesAcrossPagesAsync(lab => lab.OffersFilterAndSort = false, databaseLevel, efLevel);

    private async Task RemovesAcrossPagesAsync(
        Action<ScimFileLab> configure,
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot(Users(5)), ScimSourceSyncMode.Complete, cancellationToken);
        lab.SearchPageSize = 2;
        configure(lab);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "user1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            Definition(share: 1));

        // Assert
        Assert.Equal(4, report.PlannedUserRemovals);
        Assert.Equal(
            Enumerable.Repeat((ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deactivated), 4),
            Removals(report));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RemovalsAboveTheSafeguardAcrossSearchPages_WritesNothingAndReportsBlocked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var definition = Definition(share: 0.2, minimum: 5);
        await RunAsync(lab, Snapshot(Users(5)), ScimSourceSyncMode.Complete, cancellationToken, definition);
        var before = await ReadAsync(lab, null, cancellationToken);
        lab.SearchPageSize = 2;

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "user1001"), User(3, "1003", "user1003")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            definition);

        // Assert
        Assert.True(report.Blocked);
        Assert.Equal(3, report.PlannedUserRemovals);
        Assert.Empty(report.Results);
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    /// <summary>Creates the rows of the Users 1001, 1002 and so on, each with the login user and its number.</summary>
    private static ScimSourceRow[] Users(
        int count
    ) => Enumerable
        .Range(1, count)
        .Select(index => User(index, (1000 + index).ToString(CultureInfo.InvariantCulture), "user" + (1000 + index)))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private sealed class FixedEstimator : IScimSearchTotalEstimator
    {
        private readonly long _total;

        internal FixedEstimator(
            long total
        )
        {
            _total = total;
        }

        public string ContractId => "fixed";

        public Task<ScimSearchTotal> EstimateAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => Task.FromResult(ScimSearchTotal.Estimated(_total, "fixture"));
    }
}
