using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string OperationUpdate = "UPDATE \"Async_ScimAsyncOperations\"";

    // WHY: Only the claim of the worker sets the start of an execution; the purges and the release of a claim reset
    // it, and a failure there ends the pass before any operation runs.
    private const string OperationClaim = "SET \"Started\" = @";

    private const string UnconfirmedExecution = "Asynchronous SCIM execution did not confirm a terminal state.";

    [Fact]
    public async Task Worker_ExecutionFailsBeforeATerminalState_LogsEvent2UnderTheWorkerCategory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (failure, log) = await RestartWithFailingWorkerAsync(cancellationToken);
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AsyncUser) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        failure.Arm((command, _) => command.CommandText.StartsWith(OperationUpdate, StringComparison.Ordinal)
            && command.CommandText.Contains(OperationClaim, StringComparison.Ordinal));

        // Act
        _authority.CanRun = true;
        while (log.Entries.All(entry => entry.Message != UnconfirmedExecution))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
        }

        failure.Disarm();

        // Assert
        Assert.True(failure.Fired);
        var logged = log.Entries.First(entry => entry.Message == UnconfirmedExecution);
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal(2, logged.EventId);
        Assert.EndsWith("ScimAsyncWorker", logged.Category, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Starts the host again with a store whose commands the case can make fail, with its log, and with a worker
    ///     that waits until the case lets it run.
    /// </summary>
    private async Task<(ScimDatabaseFailure Failure, ScimTestLog Log)> RestartWithFailingWorkerAsync(
        CancellationToken cancellationToken
    )
    {
        var failure = new ScimDatabaseFailure();
        var log = new ScimTestLog();
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.CanRun = false;
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.ConfigureDbContext<Host>(options => options.AddInterceptors(failure));
                    builder.Logging.AddProvider(log);
                },
            },
            cancellationToken);

        return (failure, log);
    }
}
