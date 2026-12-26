using Doka.Scim.Accounts.Integrations;

namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteDirectoryExamplesTests : ScimDatabaseSpecification<SqliteServer>
{
    public SqliteDirectoryExamplesTests(
        SqliteServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SharedAsync_EmptyDatabase_Completes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.SharedAsync(
            DemoEngine.Sqlite,
            store.ConnectionString,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task OutboxAsync_FirstAcknowledgementLost_Completes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var recipient = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.OutboxAsync(
            DemoEngine.Sqlite,
            store.ConnectionString,
            recipient.ConnectionString,
            loseFirstAcknowledgement: true,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task CustomAsync_EmptyDatabase_Completes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.CustomAsync(
            DemoEngine.Sqlite,
            store.ConnectionString,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }
}
