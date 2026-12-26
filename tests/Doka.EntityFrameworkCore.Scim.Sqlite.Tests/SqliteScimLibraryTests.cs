namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimLibraryTests
{
    [Fact]
    public void Describe_LibraryBeforeTheFloor_NamesTheVersionAndTheBuild()
    {
        // Act
        var reason = SqliteScimLibrary.Describe("3.45.3", "2024-04-15 8653b758870e", hasJson: true);

        // Assert
        Assert.Equal(
            "The SCIM store requires SQLite 3.46.1 or later, but the loaded library is 3.45.3 "
            + "(2024-04-15 8653b758870e).",
            reason);
    }

    [Fact]
    public void Describe_BuildWithoutJson_NamesTheMissingFunctions()
    {
        // Act
        var reason = SqliteScimLibrary.Describe("3.46.1", "custom", hasJson: false);

        // Assert
        Assert.Equal(
            "The loaded SQLite library 3.46.1 (custom) has no JSON functions, which the SCIM store requires.",
            reason);
    }

    [Fact]
    public void Describe_FloorWithJson_ReportsNothing()
    {
        // Act
        var reason = SqliteScimLibrary.Describe("3.46.1", "custom", hasJson: true);

        // Assert
        Assert.Null(reason);
    }

    [Fact]
    public void Describe_VersionWithoutANumber_NamesTheReportedText()
    {
        // Act
        var reason = SqliteScimLibrary.Describe("unknown", "custom", hasJson: true);

        // Assert
        Assert.Equal(
            "The SCIM store requires SQLite 3.46.1 or later, but the loaded library is unknown (custom).",
            reason);
    }

    [Fact]
    public async Task Check_ShippedLibrary_ReportsNothing()
    {
        // Arrange
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        // Act
        var reason = SqliteScimLibrary.Check(new DbContextOptionsBuilder().Options, connection);

        // Assert
        Assert.Null(reason);
    }

    [Fact]
    public async Task Check_JsonFunctionWithoutAResultInAnUnnamedBuild_NamesTheMissingFunctions()
    {
        // Arrange
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        connection.CreateFunction<string, long?>("json_array_length", _ => null);
        connection.CreateFunction<string?>("sqlite_source_id", () => null);

        // Act
        var reason = SqliteScimLibrary.Check(new DbContextOptionsBuilder().Options, connection);

        // Assert
        Assert.Equal(
            $"The loaded SQLite library {connection.ServerVersion} (unknown build) has no JSON functions, which the "
            + "SCIM store requires.",
            reason);
    }

    [Fact]
    public async Task ExecuteSqlAsync_HostConnectionWithoutTheJsonFunctions_FailsBeforeTheCommandRuns()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        connection.CreateFunction<string, long>(
            "json_array_length",
            _ => throw new SqliteException("no such function: json_array_length", 1));

        await using var context = new DbContext(
            new DbContextOptionsBuilder().UseScimSqliteConnection(connection, "Check_")
                .Options);

        // Act
        var error = await Record.ExceptionAsync(() => context.Database.ExecuteSqlAsync($"SELECT 1", cancellationToken));

        // Assert
        Assert.Contains(
            "has no JSON functions",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }
}
