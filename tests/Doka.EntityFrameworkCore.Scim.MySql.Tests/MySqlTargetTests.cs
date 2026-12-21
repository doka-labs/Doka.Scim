namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlTargetTests : ScimDatabaseSpecification<MySqlServer>
{
    public MySqlTargetTests(
        MySqlServer server
    ) : base(server) { }

    // WHY: MariaDB and MySQL share the provider, so the answer of the server is the evidence that the cases run on
    // the target of this run.
    [Theory]
    [DatabaseLines]
    public async Task ReadVersionAsync_TestDatabase_ReportsTheTargetOfTheRun(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var mySql = database as MySqlDatabase
            ?? throw new InvalidOperationException("The MySQL server created a database of another engine.");

        // Act
        var version = await mySql.ReadVersionAsync(cancellationToken);

        // Assert
        Assert.StartsWith(Server.ReportedVersion, version, StringComparison.Ordinal);
    }
}
