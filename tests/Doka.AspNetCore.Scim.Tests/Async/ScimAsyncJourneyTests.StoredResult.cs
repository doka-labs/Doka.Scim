using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly ScimProvisioningScope s_originalScope = new("tenant", "source", "original");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_StoredCompletionUnavailable_Returns503WithoutValidatorOrTransaction(
        bool missingBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = await CompleteAsyncUserAsync("recoverable", cancellationToken);
        RequireOutcome(
            1,
            await ReplaceStoredResultAsync(completed.Txn, UnavailableResult(missingBytes), cancellationToken));

        // Act
        using var failure = await SendAsync(HttpMethod.Get, completed.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        using var error = JsonDocument.Parse(await failure.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Null(failure.Headers.ETag);
        Assert.False(failure.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_StoredCompletionUnavailableForAnotherActor_Returns404(
        bool missingBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = await CompleteAsyncUserAsync("recoverable", cancellationToken);
        RequireOutcome(
            1,
            await ReplaceStoredResultAsync(completed.Txn, UnavailableResult(missingBytes), cancellationToken));

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Get,
            completed.Route,
            new AsyncSend { Actor = "other" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    // WHY: Recovery contract: the result read fails while the stored completion is unavailable and returns the original
    // signed completion once the bytes are restored, without running the operation again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_StoredCompletionRestoredAfterAFailedRead_ReturnsTheOriginalCompletion(
        bool missingBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = await CompleteAsyncUserAsync("recoverable", cancellationToken);
        var saved = await ReadStoredResultAsync(completed.Txn, cancellationToken);
        RequireOutcome(
            1,
            await ReplaceStoredResultAsync(completed.Txn, UnavailableResult(missingBytes), cancellationToken));

        // Act
        using var failure = await SendAsync(HttpMethod.Get, completed.Route, cancellationToken);
        var restored = await ReplaceStoredResultAsync(completed.Txn, saved, cancellationToken);
        var recovered = await ResultAsync(completed.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.Equal(1, restored);
        Assert.Equal(completed.Token, recovered);
        await using var di = App.Services.CreateAsyncScope();
        Assert.Equal(
            1,
            await di
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Fact]
    public async Task EvidenceAsync_CompletedOperation_RecordsTheStatusRevisionAndOrderedTimes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = await CompleteAsyncUserAsync("history", cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var evidence = await store.EvidenceAsync(
            completed.Txn,
            s_originalScope,
            DateTimeOffset.MinValue,
            cancellationToken);

        // Assert
        Assert.NotNull(evidence);
        Assert.Equal(201, evidence.Status);
        Assert.True(evidence.ResourceRevision > 0);
        Assert.True(evidence.Completed >= evidence.Started && evidence.Started >= evidence.Accepted);
    }

    [Fact]
    public async Task EvidenceAsync_AnotherProvisioningScope_ReturnsNull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = await CompleteAsyncUserAsync("history", cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var evidence = await store.EvidenceAsync(
            completed.Txn,
            new ScimProvisioningScope("tenant", "other", "original"),
            DateTimeOffset.MinValue,
            cancellationToken);

        // Assert
        Assert.Null(evidence);
    }

    [Fact]
    public async Task PurgeAsync_ResultDeadlineReachedWithConcealment_AnswersNotFound()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartAsync(new AsyncHostOptions { ConcealRemoved = true }, cancellationToken);
        var completed = await CompleteAsyncUserAsync("history", cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var purged = await store.PurgeAsync(DateTimeOffset.MaxValue, 1, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        using var removed = await SendAsync(HttpMethod.Get, completed.Route, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
    }

    [Fact]
    public async Task PurgeAsync_ResultDeadlineReached_AnswersGoneAndKeepsTheEvidence()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = await CompleteAsyncUserAsync("history", cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var evidence = await store.EvidenceAsync(
            completed.Txn,
            s_originalScope,
            DateTimeOffset.MinValue,
            cancellationToken);

        if (evidence is null)
        {
            throw new InvalidOperationException("The arranged value evidence is missing.");
        }

        // Act
        var purged = await store.PurgeAsync(evidence.Completed, 1, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        using var gone = await SendAsync(HttpMethod.Get, completed.Route, cancellationToken);
        Assert.Equal(HttpStatusCode.Gone, gone.StatusCode);
        Assert.Equal(
            evidence,
            await store.EvidenceAsync(completed.Txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken));
    }

    [Fact]
    public async Task PurgeEvidenceAsync_AfterTheResultPurge_RemovesTheEvidenceAndForgetsTheTransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completed = await CompleteAsyncUserAsync("history", cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var evidence = await store.EvidenceAsync(
            completed.Txn,
            s_originalScope,
            DateTimeOffset.MinValue,
            cancellationToken);

        if (evidence is null)
        {
            throw new InvalidOperationException("The arranged value evidence is missing.");
        }

        RequireOutcome(1, await store.PurgeAsync(evidence.Completed, 1, cancellationToken));

        // Act
        var purged = await store.PurgeEvidenceAsync(evidence.Completed, 1, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        Assert.Null(
            await store.EvidenceAsync(completed.Txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken));

        using var expired = await SendAsync(HttpMethod.Get, completed.Route, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
    }

    private static byte[]? UnavailableResult(
        bool missingBytes
    ) => missingBytes
        ? null
        : [1, 2, 3];

    private async Task<CompletedAsyncUser> CompleteAsyncUserAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                $$"""
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}"}
                """) { Async = true },
            cancellationToken);

        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var route = "AsyncResults/" + txn;

        return new CompletedAsyncUser(txn, route, await ResultAsync(route, cancellationToken));
    }

    private async Task<byte[]?> ReadStoredResultAsync(
        string txn,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();

        return await StoredOperation(di, txn)
            .Select(item => EF.Property<byte[]?>(item, "Result"))
            .SingleAsync(cancellationToken);
    }

    private async Task<int> ReplaceStoredResultAsync(
        string txn,
        byte[]? result,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();

        return await StoredOperation(di, txn)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(item => EF.Property<byte[]?>(item, "Result"), result),
                cancellationToken);
    }

    private static IQueryable<ScimAsyncOperation> StoredOperation(
        AsyncServiceScope di,
        string txn
    ) => di
        .ServiceProvider
        .GetRequiredService<Host>()
        .Set<ScimAsyncOperation>()
        .Where(item => EF.Property<string>(item, "TransactionId") == txn);

    private sealed record CompletedAsyncUser(
        string Txn,
        string Route,
        string Token
    );
}
