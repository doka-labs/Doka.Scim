namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

/// <summary>Compares the server a context reaches with the server its SQL is generated for.</summary>
public sealed class PostgreSqlServerCheckTests
{
    private readonly PostgreSqlServer _server;

    public PostgreSqlServerCheckTests(
        PostgreSqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public void UseScimPostgreSql_WithoutAVersion_GeneratesSqlForPostgreSql18()
    {
        // Act
        var configured = Configured(null);

        // Assert
        Assert.Equal(new Version(18, 0), configured);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    public void UseScimPostgreSql_OlderVersionPassed_KeepsIt(
        int major
    )
    {
        // Act
        var configured = Configured(new Version(major, 0));

        // Assert
        Assert.Equal(new Version(major, 0), configured);
    }

    [Theory]
    [InlineData("17.6 (Debian 17.6-1.pgdg13+1)", 18, "The context generates SQL for PostgreSQL 18.0, but the server")]
    [InlineData("14.19", 15, "The SCIM store requires PostgreSQL 15.0 or later, but the server reports 14.19.")]
    public void Describe_ServerOlderThanAllowed_NamesBothVersions(
        string reported,
        int configured,
        string expected
    )
    {
        // Act
        var reason = PostgreSqlScimServer.Describe(new Version(configured, 0), reported);

        // Assert
        Assert.StartsWith(expected, reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_NewerServer_ReportsNothing()
    {
        // Act
        var reason = PostgreSqlScimServer.Describe(new Version(15, 0), "18.1");

        // Assert
        Assert.Null(reason);
    }

    [Fact]
    public async Task OpenConnectionAsync_ServerOlderThanTheConfiguredVersion_FailsWithBothVersions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateAsync(0, 0, cancellationToken);
        await using var context = new DbContext(
            new DbContextOptionsBuilder().UseScimPostgreSql(database.ConnectionString, "Check_", new Version(99, 0))
                .Options);

        // Act
        var error = await Record.ExceptionAsync(() => context.Database.OpenConnectionAsync(cancellationToken));

        // Assert
        Assert.Contains(
            "PostgreSQL 99.0",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Configured_ProviderOfTheHostWithoutAVersion_ReturnsNull()
    {
        // Arrange
        var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost")
            .Options;

        // Act
        var configured = PostgreSqlScimServer.Configured(options);

        // Assert
        Assert.Null(configured);
    }

    [Fact]
    public async Task Check_ProviderOfTheHostWithoutAVersion_AcceptsASupportedServer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateAsync(0, 0, cancellationToken);
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder().UseNpgsql(connection)
            .Options;

        // Act
        var reason = PostgreSqlScimServer.Check(options, connection);

        // Assert
        Assert.Null(reason);
    }

    private static Version? Configured(
        Version? selected
    ) => PostgreSqlScimServer.Configured(
        new DbContextOptionsBuilder().UseScimPostgreSql("Host=localhost", "Check_", selected)
            .Options);
}
