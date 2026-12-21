namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerTargetTests : ScimDatabaseSpecification<SqlServerServer>
{
    private const string Prefix = "Org_";

    private static readonly Dictionary<string, int> s_engineMajors = new(StringComparer.Ordinal)
    {
        ["sqlserver2019"] = 15,
        ["sqlserver2022"] = 16,
        ["sqlserver2025"] = 17,
    };

    public SqlServerTargetTests(
        SqlServerServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ReadScimSqlServerCompatibilityAsync_TestDatabase_ReportsTheLevelsOfTheRun(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = new DbContextOptionsBuilder().UseScimSqlServer(database.ConnectionString, Prefix, efLevel);
        await using var context = new DbContext(options.Options);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var evidence = await context.ReadScimSqlServerCompatibilityAsync(cancellationToken);

        // Assert
        Assert.Equal(efLevel, evidence.EfLevel);
        Assert.Equal(databaseLevel, evidence.DatabaseLevel);
        Assert.Equal(s_engineMajors[SqlServerServer.Target], evidence.ServerVersion?.Major);
        Assert.True(evidence.IsWithinMatrix);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadScimSqlServerCompatibilityAsync_EfLevelAboveTheDatabaseLevel_IsOutsideTheMatrix(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        Assert.SkipUnless(
            SqlServerServer.Target == "sqlserver2025" && databaseLevel == 150,
            "The mismatch needs a database at level 150 on an engine that offers level 170.");

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = new DbContextOptionsBuilder().UseScimSqlServer(database.ConnectionString, Prefix, 170);
        await using var context = new DbContext(options.Options);

        // Act
        var mismatch = await context.ReadScimSqlServerCompatibilityAsync(cancellationToken);

        // Assert
        Assert.Equal(150, mismatch.DatabaseLevel);
        Assert.Equal(170, mismatch.EfLevel);
        Assert.False(mismatch.IsWithinMatrix);
    }
}
