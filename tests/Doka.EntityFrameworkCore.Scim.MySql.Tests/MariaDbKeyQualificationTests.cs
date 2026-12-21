using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// The native UUID type and the NO PAD binary collation, which only MariaDB has, as key layouts of the store; both
/// candidates share one database, so each case runs once with the other candidate first.
/// </summary>
public sealed class MariaDbKeyQualificationTests
{
    private readonly ITestOutputHelper _output;
    private readonly MySqlServer _server;

    public MariaDbKeyQualificationTests(
        ITestOutputHelper output,
        MySqlServer server
    )
    {
        _output = output;
        _server = server;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateTablesAsync_CandidateKeyOnMariaDb_RunsOnTheReportedServerVersion(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);

        // Act
        var version = await ReadAsync<string>(lab, "SELECT VERSION() AS Value", cancellationToken);

        // Assert
        Assert.StartsWith(_server.ReportedVersion, version, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateTablesAsync_CandidateKeyOnMariaDb_UsesTheNativeColumnType(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        var expected = new Dictionary<bool, string>
        {
            [false] = "bigint",
            [true] = "uuid",
        }[uuid];

        // Act
        var columnType = await ReadColumnAsync(lab, "DATA_TYPE", cancellationToken);

        // Assert
        Assert.Equal(expected, columnType);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateTablesAsync_CandidateKeyOnMariaDb_IncrementsOnlyTheNumericKey(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);

        // Act
        var extra = await ReadColumnAsync(lab, "EXTRA", cancellationToken);

        // Assert
        Assert.Equal(!uuid, extra.Contains("auto_increment", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SeedAsync_CandidateKeyOnMariaDb_IssuesInsertStatements(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        var before = await ReadInsertsAsync(lab, cancellationToken);

        // Act
        var written = await lab.SeedAsync();

        // Assert
        var inserts = await ReadInsertsAsync(lab, cancellationToken) - before;
        var bytes = await ReadTableBytesAsync(lab, uuid, cancellationToken);
        _output.WriteLine(
            FormattableString.Invariant($"uuid={uuid} otherFirst={otherFirst} users={ICandidateLab.Users} ")
            + FormattableString.Invariant($"writeMs={written.TotalMilliseconds:F3} ")
            + FormattableString.Invariant($"insertStatements={inserts} estimatedTableAndIndexBytes={bytes}"));

        Assert.True(inserts > 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExplainAsync_FilteredMemberPageOnMariaDb_ReadsThroughAKey(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        await lab.SeedAsync();
        await using var explain = lab
            .PageQuery()
            .CreateDbCommand();

        explain.CommandText = "EXPLAIN FORMAT=JSON " + explain.CommandText;

        // Act
        var plan = await explain.ExecuteScalarAsync(cancellationToken);

        // Assert
        var json = Assert.IsType<string>(plan);
        Assert.True(JsonNode.Parse(json) is JsonObject root && root.ContainsKey("query_block"));
        Assert.Contains("\"key\":", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ToListAsync_FilteredMemberPageOnMariaDb_ReturnsTheMembersInWireIdOrder(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        await lab.SeedAsync();

        // Act
        var page = await lab
            .PageQuery()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(["user-0003", "user-0011", "user-0019", "user-0027"], page);
        Assert.Equal(ICandidateLab.Users, await lab.CountMembersAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SaveChangesAsync_EdgeToAMemberOfAnotherSourceOnMariaDb_FailsOnTheForeignKey(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        await lab.SeedAsync();

        // Act
        var error = await lab.InsertForeignMemberAsync();

        // Assert
        Assert.True(
            Assert.IsType<DbUpdateException>(error)
                .InnerException is MySqlException { Number: 1452 });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SaveChangesAsync_DuplicateWireIdInARolledBackTransactionOnMariaDb_FailsAsADuplicate(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        await lab.SeedAsync();

        // Act
        var error = await lab.InsertDuplicateAndRollBackAsync();

        // Assert
        Assert.True(
            Assert.IsType<DbUpdateException>(error)
                .InnerException is MySqlException { Number: 1062 });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SaveChangesAsync_DuplicateWireIdInARolledBackTransactionOnMariaDb_KeepsEveryRow(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        await lab.SeedAsync();

        // Act
        await lab.InsertDuplicateAndRollBackAsync();

        // Assert
        Assert.Equal(
            (ICandidateLab.Users, 1, ICandidateLab.Users * 2),
            (await lab.CountMembersAsync(), await lab.ReadGroupRevisionAsync(), await lab.CountFieldsAsync()));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SaveChangesAsync_ConcurrentDuplicateWireIdsOnMariaDb_StoreOneResource(
        bool uuid,
        bool otherFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateMariaDbDatabase("scim_key_qualification");
        await container.StartAsync(cancellationToken);
        await using var lab = await StartAsync(container.GetConnectionString(), uuid, otherFirst, cancellationToken);
        await lab.SeedAsync();

        // Act
        var outcomes = await lab.RaceDuplicateInsertsAsync(IsDuplicate);

        // Assert
        Assert.Single(outcomes, success => success);
        Assert.Equal(1, await lab.CountResourcesAsync("contended-id"));
    }

    private static bool IsDuplicate(
        DbUpdateException error
    ) => error.InnerException is MySqlException { Number: 1062 };

    /// <summary>
    /// Opens the candidate of the case, after the other candidate ran its workload when it goes first.
    /// </summary>
    private async Task<ICandidateLab> StartAsync(
        string connection,
        bool uuid,
        bool otherFirst,
        CancellationToken cancellationToken
    )
    {
        if (otherFirst)
        {
            await using var other = await OpenAsync(connection, !uuid, cancellationToken);
            await other.ArrangeWorkloadAsync(cancellationToken);
        }

        return await OpenAsync(connection, uuid, cancellationToken);
    }

    private Task<ICandidateLab> OpenAsync(
        string connection,
        bool uuid,
        CancellationToken cancellationToken
    ) => CandidateLab.StartAsync(
        uuid,
        builder => builder.UseMySql(connection, _server.Version),
        KeyLayout.MariaDb,
        ownServices: false,
        cancellationToken);

    private static Task<T> ReadAsync<T>(
        ICandidateLab lab,
        string sql,
        CancellationToken cancellationToken
    ) => lab
        .Context
        .Database
        .SqlQueryRaw<T>(sql)
        .SingleAsync(cancellationToken);

    private static Task<string> ReadColumnAsync(
        ICandidateLab lab,
        string column,
        CancellationToken cancellationToken
    ) => ReadAsync<string>(
        lab,
        $"SELECT {column} AS Value FROM information_schema.COLUMNS "
        + $"WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{lab.Table}' AND COLUMN_NAME = 'Key'",
        cancellationToken);

    private static Task<long> ReadInsertsAsync(
        ICandidateLab lab,
        CancellationToken cancellationToken
    ) => ReadAsync<long>(
        lab,
        "SELECT CAST(VARIABLE_VALUE AS SIGNED) AS Value FROM information_schema.SESSION_STATUS "
        + "WHERE VARIABLE_NAME = 'COM_INSERT'",
        cancellationToken);

    private static Task<long> ReadTableBytesAsync(
        ICandidateLab lab,
        bool uuid,
        CancellationToken cancellationToken
    )
    {
        var prefix = new Dictionary<bool, string>
        {
            [false] = "Auto_",
            [true] = "Uuid_",
        }[uuid];

        return ReadAsync<long>(
            lab,
            "SELECT CAST(SUM(DATA_LENGTH + INDEX_LENGTH) AS SIGNED) AS Value FROM information_schema.TABLES "
            + $"WHERE TABLE_SCHEMA = DATABASE() AND LEFT(TABLE_NAME, {prefix.Length}) = '{prefix}'",
            cancellationToken);
    }
}
