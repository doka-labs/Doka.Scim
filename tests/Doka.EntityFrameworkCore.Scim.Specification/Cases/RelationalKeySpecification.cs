namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Both key layouts of the store, 64-bit numbers and UUIDs, on the engine of the test application.</summary>
public abstract class RelationalKeySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private readonly ITestOutputHelper _output;

    protected RelationalKeySpecification(
        TServer server,
        ITestOutputHelper output
    ) : base(server)
    {
        _output = output;
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateTablesAsync_CandidateStore_RunsOnTheEngineVersionOfTheDatabaseLine(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, false, cancellationToken);

        // Act
        var version = await ReadScalarAsync(lab.Context, VersionQueryOf(database.Engine), cancellationToken);

        // Assert
        Assert.StartsWith(ExpectedVersionOf(database), version, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateTablesAsync_CandidateKey_UsesTheColumnTypeOfTheLayout(
        int databaseLevel,
        int efLevel,
        bool uuid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, uuid, cancellationToken);
        var expected = ExpectedTypeOf(database.Engine, uuid);

        // Act
        var columnType = await ReadScalarAsync(
            lab.Context,
            ColumnTypeQueryOf(database.Engine, lab.Table),
            cancellationToken);

        // Assert
        Assert.StartsWith(expected, columnType, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_UuidKeyStoredAsBytes_KeepsTheUuidDigits(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipUnless(
            LayoutOf(database.Engine)
                .ConvertUuidToBytes,
            "Only this engine stores UUIDs as bytes.");

        await using var lab = await StartAsync(database, true, cancellationToken);

        // Act
        await lab.SeedAsync();

        // Assert
        var (expected, stored) = await lab.ReadStoredGroupKeyAsync();
        Assert.Equal(expected, stored, ignoreCase: true);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateTablesAsync_OnSqlite_RunsOnSqlite3461OrLater(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipUnless(database.Engine == "sqlite", "The minimum engine version is a SQLite requirement.");
        await using var lab = await StartAsync(database, false, cancellationToken);

        // Act
        var version = await ReadScalarAsync(lab.Context, VersionQueryOf(database.Engine), cancellationToken);

        // Assert
        Assert.True(
            Version.Parse(
                version
                    .Split(' ')[0])
            >= new Version(3, 46, 1));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateTablesAsync_OnSqlServer_RunsAtTheCompatibilityLevelOfTheDatabaseLine(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipUnless(database.Engine == "sqlserver", "Compatibility levels are a SQL Server setting.");
        await using var lab = await StartAsync(database, false, cancellationToken);

        // Act
        var level = await ReadScalarAsync(
            lab.Context,
            "SELECT CAST(compatibility_level AS nvarchar) FROM sys.databases WHERE name = DB_NAME()",
            cancellationToken);

        // Assert
        Assert.Equal(database.DatabaseLevel.ToString(CultureInfo.InvariantCulture), level);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ToListAsync_FilteredMemberPage_ReturnsTheMembersInWireIdOrder(
        int databaseLevel,
        int efLevel,
        bool uuid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, uuid, cancellationToken);
        var written = await lab.SeedAsync();
        var watch = Stopwatch.StartNew();

        // Act
        var page = await lab
            .PageQuery()
            .ToListAsync(cancellationToken);

        // Assert
        _output.WriteLine(
            FormattableString.Invariant($"engine={database.Engine} uuid={uuid} databaseLevel={database.DatabaseLevel} ")
            + FormattableString.Invariant($"efLevel={database.EfLevel} writeMs={written.TotalMilliseconds:F3} ")
            + FormattableString.Invariant($"pageMs={watch.Elapsed.TotalMilliseconds:F3}"));

        Assert.Equal(["user-0003", "user-0011", "user-0019", "user-0027"], page);
        Assert.Equal(ICandidateLab.Users, await lab.CountMembersAsync());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SaveChangesAsync_EdgeToAMemberOfAnotherSource_FailsOnTheForeignKey(
        int databaseLevel,
        int efLevel,
        bool uuid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, uuid, cancellationToken);
        await lab.SeedAsync();

        // Act
        var error = await lab.InsertForeignMemberAsync();

        // Assert
        var failure = Assert.IsType<DbUpdateException>(error);
        Assert.True(failure.InnerException is { } inner && database.IsForeignKeyViolation(inner));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SaveChangesAsync_DuplicateWireIdInARolledBackTransaction_FailsAsADuplicate(
        int databaseLevel,
        int efLevel,
        bool uuid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, uuid, cancellationToken);
        await lab.SeedAsync();

        // Act
        var error = await lab.InsertDuplicateAndRollBackAsync();

        // Assert
        var failure = Assert.IsType<DbUpdateException>(error);
        Assert.True(failure.InnerException is { } inner && database.IsUniqueViolation(inner));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SaveChangesAsync_DuplicateWireIdInARolledBackTransaction_KeepsEveryRow(
        int databaseLevel,
        int efLevel,
        bool uuid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, uuid, cancellationToken);
        await lab.SeedAsync();

        // Act
        await lab.InsertDuplicateAndRollBackAsync();

        // Assert
        Assert.Equal(
            (ICandidateLab.Users, 1, ICandidateLab.Users * 2),
            (await lab.CountMembersAsync(), await lab.ReadGroupRevisionAsync(), await lab.CountFieldsAsync()));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SaveChangesAsync_ConcurrentDuplicateWireIds_StoreOneResource(
        int databaseLevel,
        int efLevel,
        bool uuid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, uuid, cancellationToken);
        await lab.SeedAsync();

        // Act
        var outcomes = await lab.RaceDuplicateInsertsAsync(error
            => error.InnerException is { } inner && database.IsUniqueViolation(inner));

        // Assert
        Assert.Single(outcomes, success => success);
        Assert.Equal(1, await lab.CountResourcesAsync("contended-id"));
    }

    private static KeyLayout LayoutOf(
        string engine
    ) => engine switch
    {
        "sqlite" => new KeyLayout("BLOB", "BINARY", ConvertUuidToBytes: true),
        "postgres" => new KeyLayout("uuid", "C"),
        "sqlserver" => new KeyLayout("uniqueidentifier", "Latin1_General_100_BIN2"),
        "mysql" => new KeyLayout("binary(16)", "utf8mb4_0900_bin", ConvertUuidToBytes: true),
        _ => KeyLayout.MariaDb,
    };

    private static string ExpectedVersionOf(
        ScimTestDatabase database
    ) => database.Engine switch
    {
        "postgres" => "PostgreSQL "
            + database
                .Tag
                .Split('-')[0],
        "sqlserver" => database.Tag[..4] switch
        {
            "2019" => "15.", "2022" => "16.", "2025" => "17.", _ => throw new InvalidOperationException(database.Tag),
        },
        "sqlite" => "3.",
        _ => database.Tag,
    };

    private static string VersionQueryOf(
        string engine
    ) => engine switch
    {
        "sqlite" => "SELECT sqlite_version() || ' ' || sqlite_source_id()",
        "sqlserver" => "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar)",
        _ => "SELECT VERSION()",
    };

    private static string ColumnTypeQueryOf(
        string engine,
        string table
    ) => engine switch
    {
        "sqlite" => $"SELECT type FROM pragma_table_info('{table}') WHERE name = 'Key'",
        "postgres" => "SELECT udt_name FROM information_schema.columns WHERE table_schema=current_schema() "
            + $"AND table_name='{table}' AND column_name='Key'",
        "sqlserver" =>
            $"SELECT DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME='{table}' AND COLUMN_NAME='Key'",
        _ => "SELECT COLUMN_TYPE FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() "
            + $"AND TABLE_NAME='{table}' AND COLUMN_NAME='Key'",
    };

    /// <summary>The key column type the layout of an engine declares.</summary>
    private static string ExpectedTypeOf(
        string engine,
        bool uuid
    ) => new Dictionary<bool, string>
    {
        [false] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["postgres"] = "int8",
            ["sqlite"] = "INTEGER",
        }.GetValueOrDefault(engine, "bigint"),
        [true] = LayoutOf(engine)
            .UuidType,
    }[uuid];

    private static async Task<string> ReadScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;

        return await command.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The scalar query returned no text.");
    }

    private static Task<ICandidateLab> StartAsync(
        ScimTestDatabase database,
        bool uuid,
        CancellationToken cancellationToken
    ) => CandidateLab.StartAsync(
        uuid,
        builder => database.UseHost(builder),
        LayoutOf(database.Engine),
        ownServices: true,
        cancellationToken);
}
