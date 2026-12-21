namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// The schema fingerprint that decides whether a pooled database may serve the next case, on MariaDB and MySQL.
/// </summary>
public sealed class MySqlDatabasePoolTests
{
    private const string Tables = """
        CREATE TABLE `Left` (`Value` int NOT NULL);
        CREATE TABLE `Right` (`Value` int NOT NULL);
        """;

    private readonly MySqlServer _server;

    public MySqlDatabasePoolTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task FingerprintAsync_CaseAddedACheckConstraint_ReturnsAnotherFingerprint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var database = await CreateAsync(Tables, cancellationToken);
        var before = await FingerprintAsync(database, cancellationToken);

        // Act
        await ExecuteAsync(
            database,
            "ALTER TABLE `Left` ADD CONSTRAINT `Positive` CHECK (`Value` > 0)",
            cancellationToken);

        var after = await FingerprintAsync(database, cancellationToken);

        // Assert
        Assert.NotEqual(before, after);
    }

    [Fact]
    public async Task FingerprintAsync_SameCheckConstraintOnAnotherTable_ReturnsAnotherFingerprint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var left = await CreateAsync(
            Tables + "ALTER TABLE `Left` ADD CONSTRAINT `Positive` CHECK (`Value` > 0);",
            cancellationToken);

        var right = await CreateAsync(
            Tables + "ALTER TABLE `Right` ADD CONSTRAINT `Positive` CHECK (`Value` > 0);",
            cancellationToken);

        // Act
        var onLeft = await FingerprintAsync(left, cancellationToken);
        var onRight = await FingerprintAsync(right, cancellationToken);

        // Assert
        Assert.NotEqual(onLeft, onRight);
    }

    [Fact]
    public async Task FingerprintAsync_UnchangedSchemaWithCheckConstraint_ReturnsTheSameFingerprint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var database = await CreateAsync(
            Tables + "ALTER TABLE `Left` ADD CONSTRAINT `Positive` CHECK (`Value` > 0);",
            cancellationToken);

        // Act
        var first = await FingerprintAsync(database, cancellationToken);
        var second = await FingerprintAsync(database, cancellationToken);

        // Assert
        Assert.Equal(first, second);
    }

    private async Task<string> CreateAsync(
        string schema,
        CancellationToken cancellationToken
    )
    {
        var name = "pool_"
            + Guid
                .NewGuid()
                .ToString("N")[..16];

        await _server.ExecuteAsync($"CREATE DATABASE `{name}`", cancellationToken);
        await ExecuteAsync(name, schema, cancellationToken);

        return name;
    }

    private async Task ExecuteAsync(
        string database,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new MySqlConnection(_server.Connection(database, pooled: false));

        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<string> FingerprintAsync(
        string database,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new MySqlConnection(_server.Connection(string.Empty, pooled: false));
        await connection.OpenAsync(cancellationToken);

        return await MySqlDatabasePool.FingerprintAsync(connection, database);
    }
}
