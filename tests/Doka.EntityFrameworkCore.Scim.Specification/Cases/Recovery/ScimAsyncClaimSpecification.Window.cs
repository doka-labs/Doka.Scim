using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncClaimSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReadPendingWindowAsync_ClaimedOperation_ReturnsItOnceItsProvisionalTimeIsReached(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var claimed = await AcceptAsync(claims.Store, cancellationToken);
        await ClaimAsync(claims, ScimAsyncStates.Accepted(claimed), cancellationToken);

        // Act
        claims.Clock.Now += AttemptWindow - TimeSpan.FromTicks(1);
        var before = await DueAsync(claims, cancellationToken);
        claims.Clock.Now += TimeSpan.FromTicks(1);
        var reached = await DueAsync(claims, cancellationToken);

        // Assert
        Assert.Empty(before);
        Assert.Equal([claimed.TransactionId], reached);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadPendingWindowAsync_FortyWaitingOperationsBeforeADueOne_ReturnsTheDueOneFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        for (var index = 0; index < 40; index++)
        {
            var waiting = await AcceptAsync(claims.Store, cancellationToken);
            await PostponeAsync(claims, ScimAsyncStates.Accepted(waiting), cancellationToken);
        }

        claims.Clock.Now += TimeSpan.FromTicks(1);
        var due = await AcceptAsync(claims.Store, cancellationToken);

        // Act
        var pending = await claims.Store.ReadPendingWindowAsync(1, DueNow(claims), null, null, cancellationToken);

        // Assert
        Assert.Equal(
            due.TransactionId,
            Assert.Single(pending)
                .Intent.TransactionId);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadPendingWindowAsync_EarlierPartWaits_ReturnsLaterPartsOnlyAfterTheOrderEnds(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var parts = await AcceptBatchAsync(claims.Store, 3, cancellationToken);
        var waiting = await PostponeAsync(claims, ScimAsyncStates.Accepted(parts[0]), cancellationToken);

        // Act
        var ordered = await DueAsync(claims, cancellationToken);
        var end = await claims.Store.FindPendingEndAsync(DueNow(claims), cancellationToken);
        var released = await claims.Store.ReadPendingWindowAsync(
            8,
            new ScimAsyncDueFilter(claims.Clock.Now, claims.Clock.Now),
            null,
            null,
            cancellationToken);

        // Assert
        Assert.True(waiting.Due > claims.Clock.Now);
        Assert.Empty(ordered);
        Assert.Null(end);
        Assert.Equal(
            [parts[1].TransactionId, parts[2].TransactionId],
            released
                .Select(record => record.Intent.TransactionId)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(0L, true)]
    [DatabaseLines(1L, false)]
    public async Task ReadPendingWindowAsync_OnlyWaitingParts_ReturnsTheLaterPartOnceTheOrderEnded(
        int databaseLevel,
        int efLevel,
        long ticksAfterTheOrder,
        bool selected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);
        var parts = await AcceptBatchAsync(claims.Store, 2, cancellationToken);
        var filter = new ScimAsyncDueFilter(
            claims.Clock.Now,
            claims.Clock.Now - TimeSpan.FromTicks(ticksAfterTheOrder),
            OnlyWaiting: true);

        // Act
        var waiting = await claims.Store.ReadPendingWindowAsync(8, filter, null, null, cancellationToken);
        var end = await claims.Store.FindPendingEndAsync(filter, cancellationToken);

        // Assert
        Assert.Equal(
            selected
                ? [parts[1].TransactionId]
                : [],
            waiting
                .Select(record => record.Intent.TransactionId)
                .ToArray());

        Assert.Equal(selected, end is not null);
    }

    // WHY: The pass can complete the first part and then reaches the others, so they belong to its window.
    [Theory]
    [DatabaseLines]
    public async Task FindPendingEndAsync_LaterPartsWaitForADueOne_ReturnsTheLastPart(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var parts = await AcceptBatchAsync(claims.Store, 3, cancellationToken);

        // Act
        var due = await DueAsync(claims, cancellationToken);
        var end = await claims.Store.FindPendingEndAsync(DueNow(claims), cancellationToken);

        // Assert
        Assert.Equal([parts[0].TransactionId], due);
        Assert.Equal(parts[2].TransactionId, end?.TransactionId);
    }
}
