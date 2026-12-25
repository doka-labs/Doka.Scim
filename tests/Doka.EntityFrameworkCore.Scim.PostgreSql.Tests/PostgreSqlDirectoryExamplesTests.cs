using Doka.Scim.Accounts.Integrations;

namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlDirectoryExamplesTests : ScimDatabaseSpecification<PostgreSqlServer>
{
    public PostgreSqlDirectoryExamplesTests(
        PostgreSqlServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SharedAsync_EmptyDatabase_Completes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        SkipBelowTheVersionOfTheSample();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.SharedAsync(
            DemoEngine.PostgreSql,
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
        SkipBelowTheVersionOfTheSample();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var recipient = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.OutboxAsync(
            DemoEngine.PostgreSql,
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
        SkipBelowTheVersionOfTheSample();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.CustomAsync(
            DemoEngine.PostgreSql,
            store.ConnectionString,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    // WHY: The sample generates SQL for PostgreSQL 18, and the store refuses a server older than that.
    private void SkipBelowTheVersionOfTheSample() => Assert.SkipWhen(
        Server.IsOlderThan(18),
        "The sample is configured for PostgreSQL 18.");
}
