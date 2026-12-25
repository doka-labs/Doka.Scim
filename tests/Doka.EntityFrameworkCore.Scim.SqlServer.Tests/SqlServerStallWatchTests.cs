namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerStallWatchTests : ScimDatabaseSpecification<SqlServerServer>
{
    public SqlServerStallWatchTests(
        SqlServerServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ReadWaitsAsync_RequestBlockedByAnotherSession_NamesTheWaitAndTheBlockingSession(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var holder = await OpenAsync(database, cancellationToken);
        await using var waiter = await OpenAsync(database, cancellationToken);
        await using var observer = await OpenAsync(database, cancellationToken);
        await ExecuteAsync(holder, "CREATE TABLE Held (Id int)", cancellationToken);
        await ExecuteAsync(holder, "BEGIN TRANSACTION; INSERT INTO Held VALUES (1)", cancellationToken);
        var blocked = ExecuteAsync(waiter, "UPDATE Held SET Id = 2", cancellationToken);
        var expected = FormattableString.Invariant($"blocked by session {holder.ServerProcessId} (sleeping, 1 open");

        // Act
        string? wait = null;
        while (wait is null)
        {
            var waits = await SqlServerStallWatch.ReadWaitsAsync(observer, TimeSpan.Zero, cancellationToken);
            wait = waits.FirstOrDefault(entry => entry.Contains(expected, StringComparison.Ordinal));
        }

        // Assert
        await ExecuteAsync(holder, "ROLLBACK", cancellationToken);
        await blocked;
        Assert.Contains("for LCK_M_", wait, StringComparison.Ordinal);
        Assert.DoesNotContain("Held", wait, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadRefusedLoginsAsync_LoginToAMissingDatabase_ReturnsTheRefusal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var observer = await OpenAsync(database, cancellationToken);
        var before = await SqlServerStallWatch.ReadRefusedLoginsAsync(observer, cancellationToken);
        await using var missing = new SqlConnection(
            new SqlConnectionStringBuilder(database.ConnectionString) { InitialCatalog = "scim_missing" }
                .ConnectionString);

        // Act
        var error = await Record.ExceptionAsync(() => missing.OpenAsync(cancellationToken));

        // Assert
        Assert.Equal(
            4060,
            Assert.IsType<SqlException>(error)
                .Number);

        var after = await SqlServerStallWatch.ReadRefusedLoginsAsync(observer, cancellationToken);
        Assert.True(after.Count > before.Count);
    }

    private static async Task<SqlConnection> OpenAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    )
    {
        var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        return connection;
    }

    private static async Task ExecuteAsync(
        SqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
