using Doka.Scim.Accounts.Integrations;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

public sealed class DirectoryExamplesTests
{
    private readonly MySqlServer _server;

    public DirectoryExamplesTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task OutboxAsync_FirstAcknowledgementLost_CompletesAgainstTheSampleDatabases()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await StartSampleAsync("source", cancellationToken);
        await using var recipient = await StartSampleAsync("recipient", cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.OutboxAsync(
            DemoEngine.MariaDb,
            store.GetConnectionString(),
            recipient.GetConnectionString(),
            loseFirstAcknowledgement: true,
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public async Task SharedAsync_SampleDatabase_Completes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await StartSampleAsync("source", cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.SharedAsync(
            DemoEngine.MariaDb,
            store.GetConnectionString(),
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public async Task CustomAsync_SampleDatabase_Completes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await StartSampleAsync("source", cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => DirectoryExamples.CustomAsync(
            DemoEngine.MariaDb,
            store.GetConnectionString(),
            cancellationToken));

        // Assert
        Assert.Null(error);
    }

    private async Task<MySqlDatabase> StartSampleAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        var database = _server.CreateSampleDatabase(name);
        await database.StartAsync(cancellationToken);

        return database;
    }
}
