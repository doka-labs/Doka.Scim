using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task Worker_HistoryLifetimeElapsed_ForgetsTheTransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(
            new ScimAsyncOptions
            {
                WorkerInterval = TimeSpan.FromMilliseconds(50),
                RetryDelay = s_promptRetry,
                MaximumRetryDelay = s_promptRetry,
                ResultLifetime = TimeSpan.FromMilliseconds(1),
                HistoryLifetime = TimeSpan.FromMilliseconds(1),
            },
            null,
            cancellationToken);

        var txn = await AcceptAsync("Users", QueuedUser, cancellationToken);

        // Act
        _authority.CanRun = true;
        while (await CountAsyncOperationsAsync(cancellationToken) > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(30), cancellationToken);
        }

        using var response = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Worker_ResultExpiredWithinTheHistoryLifetime_KeepsTheEvidence()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(
            new ScimAsyncOptions
            {
                WorkerInterval = TimeSpan.FromMilliseconds(50),
                RetryDelay = s_promptRetry,
                MaximumRetryDelay = s_promptRetry,
                ResultLifetime = TimeSpan.FromMilliseconds(1),
            },
            null,
            cancellationToken);

        var txn = await AcceptAsync("Users", QueuedUser, cancellationToken);

        // Act
        _authority.CanRun = true;
        while (!await ResultRemovedAsync())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(30), cancellationToken);
        }

        using var response = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        await using var lifetime = App.Services.CreateAsyncScope();
        var evidence = await lifetime
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .EvidenceAsync(txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken);

        Assert.NotNull(evidence);

        async Task<bool> ResultRemovedAsync()
        {
            await using var di = App.Services.CreateAsyncScope();

            return await di
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimAsyncOperation>()
                .AnyAsync(
                    row => EF.Property<long?>(row, "Completed") != null && EF.Property<byte[]?>(row, "Result") == null,
                    cancellationToken);
        }
    }

    // WHY: The two parts complete at different times, the first window ends, and the second result is read: only this
    // sequence shows that each part keeps its own window.
    [Fact]
    public async Task GetBulkChild_EarlierCompletedPartExpired_KeepsTheResultOfTheLaterCompletedPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, authority) = await SubmitStuckBulkAsync([StuckUser, IndependentGroup], null, cancellationToken);
        await ReadSignedCompletionAsync(directory + "/1", cancellationToken);

        // Act
        await using var lifetime = App.Services.CreateAsyncScope();
        var firstCompleted = await lifetime
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>()
            .MaxAsync(row => EF.Property<long?>(row, "Completed"), cancellationToken);

        authority.Users = UserAnswer.Grant;
        await ReadSignedCompletionAsync(directory + "/0", cancellationToken);
        var purged = await lifetime
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .PurgeAsync(new DateTimeOffset(Assert.IsType<long>(firstCompleted), TimeSpan.Zero), 10, cancellationToken);

        using var expired = await SendAsync(HttpMethod.Get, directory + "/1", cancellationToken);
        using var kept = await SendAsync(HttpMethod.Get, directory + "/0", cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        Assert.Equal(HttpStatusCode.Gone, expired.StatusCode);
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
    }
}
