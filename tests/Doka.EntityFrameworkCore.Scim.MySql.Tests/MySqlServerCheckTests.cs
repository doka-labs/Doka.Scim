using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>Compares the server a context reaches with the server its SQL is generated for.</summary>
public sealed class MySqlServerCheckTests
{
    private readonly MySqlServer _server;

    public MySqlServerCheckTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public void UseScimMySql_WithoutAServer_GeneratesSqlForMariaDb123()
    {
        // Act
        var configured = Configured(null);

        // Assert
        Assert.True(configured.IsMariaDb);
        Assert.Equal(new Version(12, 3), configured.Version);
    }

    [Fact]
    public void UseScimMySql_MySqlSelected_GeneratesSqlForMySql97()
    {
        // Act
        var configured = Configured(ScimMySqlServers.MySql);

        // Assert
        Assert.False(configured.IsMariaDb);
        Assert.Equal(new Version(9, 7), configured.Version);
    }

    [Fact]
    public void UseScimMySql_MySql84Passed_KeepsMySql84()
    {
        // Act
        var configured = Configured(MySqlServerVersion.MySql(new Version(8, 4)));

        // Assert
        Assert.False(configured.IsMariaDb);
        Assert.Equal(new Version(8, 4), configured.Version);
    }

    [Theory]
    [InlineData("10.11.14-MariaDB-ubu2204", "10.11")]
    [InlineData("12.3.1-MariaDB", "11.8")]
    [InlineData("11.8.3-MariaDB", "11.8.6")]
    public void Describe_MariaDbOfTheConfiguredLineOrLater_ReportsNothing(
        string reported,
        string configured
    )
    {
        // Act
        var reason = ScimMySqlServers.Describe(MySqlServerVersion.MariaDb(Version.Parse(configured)), reported);

        // Assert
        Assert.Null(reason);
    }

    [Theory]
    [InlineData("11.8.3-MariaDB", "12.3", "The context generates SQL for MariaDB 12.3, but the server reports")]
    [InlineData("10.6.22-MariaDB", "12.3", "The SCIM store requires MariaDB 10.11 or later, but the server reports")]
    [InlineData("9.7.1", "12.3", "The context generates SQL for MariaDB, but the server reports MySQL 9.7.1.")]
    public void Describe_ServerThatDoesNotFitMariaDb_NamesTheConfigurationAndTheServer(
        string reported,
        string configured,
        string expected
    )
    {
        // Act
        var reason = ScimMySqlServers.Describe(MySqlServerVersion.MariaDb(Version.Parse(configured)), reported);

        // Assert
        Assert.StartsWith(expected, reason, StringComparison.Ordinal);
        Assert.Contains(reported, reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("5.5.5-10.11.20-MariaDB-ubu2204", "10.11.20-MariaDB-ubu2204")]
    [InlineData("11.8.10-MariaDB", "11.8.10-MariaDB")]
    [InlineData("5.5.5-log", "5.5.5-log")]
    public void WithoutReplicationPrefix_ReportedVersion_DropsOnlyThePrefixOfMariaDb(
        string reported,
        string expected
    )
    {
        // Act
        var version = ScimMySqlServers.WithoutReplicationPrefix(reported);

        // Assert
        Assert.Equal(expected, version);
    }

    [Fact]
    public void Describe_MySqlOlderThanTheConfiguredLine_NamesBothVersions()
    {
        // Act
        var reason = ScimMySqlServers.Describe(ScimMySqlServers.MySql, "8.4.6");

        // Assert
        Assert.StartsWith(
            "The context generates SQL for MySQL 9.7, but the server reports 8.4.6.",
            reason,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenConnectionAsync_ServerOfTheOtherProduct_FailsWithTheSelectionHint()
    {
        // Arrange
        var other = MySqlServer.IsMariaDb
            ? ScimMySqlServers.MySql
            : ScimMySqlServers.MariaDb;

        await using var context = Context(other);

        // Act
        var error = await Record.ExceptionAsync(() => context.Database.OpenConnectionAsync(
            TestContext.Current.CancellationToken));

        // Assert
        var expected = MySqlServer.IsMariaDb
            ? "ScimMySqlServers.MariaDb"
            : "ScimMySqlServers.MySql";

        Assert.Contains(
            expected,
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public async Task OpenConnectionAsync_ServerOlderThanTheConfiguredLine_FailsWithBothVersions()
    {
        // Arrange
        await using var context = Context(FutureServer());

        // Act
        var error = await Record.ExceptionAsync(() => context.Database.OpenConnectionAsync(
            TestContext.Current.CancellationToken));

        // Assert
        var message = Assert.IsType<InvalidOperationException>(error)
            .Message;

        Assert.Contains("99.0", message, StringComparison.Ordinal);
        Assert.Contains(_server.Tag, message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteSqlAsync_ConnectionTheHostOpenedOnAnOlderServer_FailsBeforeTheCommandRuns()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = new MySqlConnectionStringBuilder(_server.Connection("mysql", pooled: false))
        {
            GuidFormat = MySqlGuidFormat.Binary16,
        };

        await using var connection = new MySqlConnection(settings.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseScimMySqlConnection(connection, "Check_", FutureServer())
                .EnableServiceProviderCaching(false)
                .Options);

        // Act
        var error = await Record.ExceptionAsync(() => context.Database.ExecuteSqlAsync($"SELECT 1", cancellationToken));

        // Assert
        Assert.Contains(
            "99.0",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenConnectionAsync_ServerOfTheConfiguredLine_Opens()
    {
        // Arrange
        await using var context = Context(_server.Version);

        // Act
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>Creates a line newer than every server of the product, which the provider has to be told to accept.</summary>
    private static MySqlServerVersion FutureServer()
    {
        var version = new Version(99, 0);

        return MySqlServer.IsMariaDb
            ? MySqlServerVersion.MariaDb(version, MySqlServerVersionCompatibilityMode.AllowUnsupported)
            : MySqlServerVersion.MySql(version, MySqlServerVersionCompatibilityMode.AllowUnsupported);
    }

    // WHY: EF Core throws once a process caches twenty internal service providers, and every server version needs one.
    private DbContext Context(
        MySqlServerVersion version
    ) => new(
        new DbContextOptionsBuilder()
            .UseScimMySql(_server.Connection("mysql", pooled: false), "Check_", version)
            .EnableServiceProviderCaching(false)
            .Options);

    private static MySqlServerVersion Configured(
        MySqlServerVersion? selected
    ) => Assert.IsType<MySqlServerVersion>(
        ScimMySqlServers.Configured(
            new DbContextOptionsBuilder().UseScimMySql("Server=localhost", "Check_", selected)
                .Options));
}
