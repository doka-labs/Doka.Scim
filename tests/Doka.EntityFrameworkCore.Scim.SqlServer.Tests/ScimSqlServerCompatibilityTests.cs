using System.Data;

namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class ScimSqlServerCompatibilityTests
{
    private const string Connection = "Server=127.0.0.1,1;Database=design;Integrated Security=true;Connect Timeout=1";

    [Theory]
    [InlineData(160)]
    [InlineData(170)]
    public void UseScimSqlServer_HostWithACompatibilityLevel_KeepsTheHostLevel(
        int level
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder().UseSqlServer(Connection, sql => sql.UseCompatibilityLevel(level));
        var evidence = new Dictionary<string, string>(StringComparer.Ordinal);

        // Act
        options.UseScimSqlServer(Connection, "Host_");

        // Assert
        options
            .Options
            .Extensions
            .Single(extension => extension.Info.IsDatabaseProvider)
            .Info
            .PopulateDebugInfo(evidence);

        Assert.Equal(level.ToString(CultureInfo.InvariantCulture), evidence["SqlServerCompatibilityLevel"]);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(160, null)]
    [InlineData(170, null)]
    [InlineData(170, 150)]
    public void UseScimSqlServerConnection_HostConnection_ReturnsTheBuilderAroundTheSameConnection(
        int? previous,
        int? requested
    )
    {
        // Arrange
        using var connection = new SqlConnection(Connection);
        var options = HostOptions(previous);

        // Act
        var configured = options.UseScimSqlServerConnection(connection, "Host_", requested);

        // Assert
        Assert.Same(options, configured);
        using var db = new DbContext(configured.Options);
        Assert.Same(connection, db.Database.GetDbConnection());
    }

    [Theory]
    [InlineData(null, null, 150)]
    [InlineData(160, null, 160)]
    [InlineData(170, null, 170)]
    [InlineData(170, 150, 150)]
    public void UseScimSqlServerConnection_HostAndRequestedLevels_TargetsTheEffectiveLevel(
        int? previous,
        int? requested,
        int expected
    )
    {
        // Arrange
        using var connection = new SqlConnection(Connection);
        var options = HostOptions(previous);

        // Act
        var configured = options.UseScimSqlServerConnection(connection, "Host_", requested);

        // Assert
        Assert.Equal(new ScimSqlServerTarget(true, expected), ScimSqlServerTarget.Read(configured.Options));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(160, null)]
    [InlineData(170, null)]
    [InlineData(170, 150)]
    public void UseScimSqlServerConnection_HostConnection_LeavesTheConnectionClosed(
        int? previous,
        int? requested
    )
    {
        // Arrange
        using var connection = new SqlConnection(Connection);
        var options = HostOptions(previous);

        // Act
        options.UseScimSqlServerConnection(connection, "Host_", requested);

        // Assert
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [Theory]
    [InlineData(15, 150, 150)]
    [InlineData(16, 150, 150)]
    [InlineData(16, 160, 150)]
    [InlineData(16, 160, 160)]
    [InlineData(17, 150, 150)]
    [InlineData(17, 160, 150)]
    [InlineData(17, 160, 160)]
    [InlineData(17, 170, 150)]
    [InlineData(17, 170, 160)]
    [InlineData(17, 170, 170)]
    public void IsWithinMatrix_DocumentedEngineAndLevels_IsTrue(
        int engine,
        int database,
        int generator
    )
    {
        // Arrange
        var compatibility = new ScimSqlServerCompatibility(new Version(engine, 0), 3, database, generator);

        // Act
        var within = compatibility.IsWithinMatrix;

        // Assert
        Assert.True(within);
    }

    [Theory]
    [InlineData(14, 3, 150, 150)]
    [InlineData(15, 3, 160, 150)]
    [InlineData(17, 3, 150, 170)]
    [InlineData(17, 3, 140, 150)]
    [InlineData(17, 3, 170, 140)]
    [InlineData(17, 5, 170, 170)]
    [InlineData(18, 3, 170, 170)]
    public void IsWithinMatrix_UnsupportedEngineEditionOrLevel_IsFalse(
        int engine,
        int edition,
        int database,
        int generator
    )
    {
        // Arrange
        var compatibility = new ScimSqlServerCompatibility(new Version(engine, 0), edition, database, generator);

        // Act
        var within = compatibility.IsWithinMatrix;

        // Assert
        Assert.False(within);
    }

    [Fact]
    public async Task ReadScimSqlServerCompatibilityAsync_ServerUnreachable_ReportsOnlyTheKnownEfLevel()
    {
        // Arrange
        var options = new DbContextOptionsBuilder().UseScimSqlServer(Connection);
        await using var db = new DbContext(options.Options);

        // Act
        var result = await db.ReadScimSqlServerCompatibilityAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(150, result.EfLevel);
        Assert.Null(result.DatabaseLevel);
        Assert.Null(result.ServerVersion);
        Assert.Null(result.IsWithinMatrix);
        Assert.IsType<SqlException>(result.Failure);
    }

    [Fact]
    public async Task ReadScimSqlServerCompatibilityAsync_NativeLevelOutsideTheMatrixAfterUseScim_IsNotWithinTheMatrix()
    {
        // Arrange
        // WHY: No level was passed to the adapter, so only the readiness evidence can refuse the native one.
        var options = new DbContextOptionsBuilder<DbContext>()
            .UseSqlServer(
                Connection,
                sql => sql
                    .UseScim()
                    .UseCompatibilityLevel(140))
            .UseScimStore("App_");

        await using var db = new DbContext(options.Options);

        // Act
        var result = await db.ReadScimSqlServerCompatibilityAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((140, false), (result.EfLevel, result.IsWithinMatrix));
    }

    [Fact]
    public void IsWithinMatrix_EditionAndDatabaseLevelUnknown_IsFalse()
    {
        // Arrange
        var compatibility = new ScimSqlServerCompatibility(new Version(15, 0), null, null, 170);

        // Act
        var within = compatibility.IsWithinMatrix;

        // Assert
        Assert.False(within);
    }

    [Fact]
    public void IsWithinMatrix_EfLevelUnknown_IsUnknown()
    {
        // Arrange
        var compatibility = new ScimSqlServerCompatibility(new Version(17, 0), 3, 170, null);

        // Act
        var within = compatibility.IsWithinMatrix;

        // Assert
        Assert.Null(within);
    }

    [Fact]
    public void UseScimSqlServer_RequestedEfLevelOutsideTheMatrix_Throws()
    {
        // Arrange
        var options = new DbContextOptionsBuilder();

        // Act
        var error = Record.Exception(() => options.UseScimSqlServer(Connection, compatibilityLevel: 140));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void UseScimSqlServer_HostEfLevelOutsideTheMatrix_Throws()
    {
        // Arrange
        var host = new DbContextOptionsBuilder().UseSqlServer(Connection, sql => sql.UseCompatibilityLevel(140));

        // Act
        var error = Record.Exception(() => host.UseScimSqlServer(Connection));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Model_ReusedFromAHigherEfLevel_Throws()
    {
        // Arrange
        var source = new DbContextOptionsBuilder().UseScimSqlServer(Connection, "Fixed_", 170);
        using var first = new DbContext(source.Options);
        var options = new DbContextOptionsBuilder().UseScimSqlServer(Connection, "Fixed_", 150);
        options.UseModel(first.Model);
        using var second = new DbContext(options.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => second.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    private static DbContextOptionsBuilder<DbContext> HostOptions(
        int? previous
    )
    {
        var options = new DbContextOptionsBuilder<DbContext>();

        return previous is { } level
            ? options.UseSqlServer(Connection, sql => sql.UseCompatibilityLevel(level))
            : options;
    }
}
