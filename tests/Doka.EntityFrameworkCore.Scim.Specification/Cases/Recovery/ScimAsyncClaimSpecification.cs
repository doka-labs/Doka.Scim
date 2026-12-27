using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncClaimSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAsyncClaimSpecification(
        TServer server
    ) : base(server) { }

    private static TimeSpan AttemptWindow => TimeSpan.FromSeconds(35);

    private static ScimProvisioningScope ClaimScope => new("tenant", "source", "actor");

    [Theory]
    [DatabaseLines]
    public async Task GetBacklogAsync_TwoAcceptedOperationsBeforeAnyClaim_CountsBothAsWaiting(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);

        // Act
        var before = await claims.Store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken);

        // Assert
        Assert.Equal(new ScimAsyncBacklog(2, 0, 0), before);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_DueOperation_CountsTheAttemptAndSetsItsProvisionalTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);

        // Act
        var claimed = await claims.Store.ClaimAsync(
            [ScimAsyncStates.Accepted(intent)],
            claims.Clock.Now + AttemptWindow,
            cancellationToken);

        // Assert
        Assert.True(claimed);
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Equal(claims.Clock.Now, record.Started);
        Assert.Equal(1, record.Attempts);
        Assert.Equal(claims.Clock.Now + AttemptWindow, record.NextAttempt);
        Assert.Null(record.Completed);
    }

    [Theory]
    [DatabaseLines(-1L, 1, 1, 0)]
    [DatabaseLines(0L, 1, 1, 0)]
    [DatabaseLines(1L, 1, 0, 1)]
    public async Task GetBacklogAsync_OneOfTwoOperationsClaimed_CountsTheClaimActiveUpToItsInstantAndStaleAfter(
        int databaseLevel,
        int efLevel,
        long ticksAfterTheClaim,
        int waiting,
        int active,
        int stale
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);
        await ClaimAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);
        var boundary = claims.Clock.Now + TimeSpan.FromTicks(ticksAfterTheClaim);

        // Act
        var backlog = await claims.Store.GetBacklogAsync(boundary, cancellationToken);

        // Assert
        Assert.Equal(new ScimAsyncBacklog(waiting, active, stale), backlog);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_TwoWorkersReadTheSameState_LetsOnlyTheFirstOneHaveIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var read = ScimAsyncStates.Accepted(intent);
        var first = await ClaimAsync(claims, read, cancellationToken);

        // Act
        var second = await claims.Store.ClaimAsync([read], DateTimeOffset.MaxValue, cancellationToken);

        // Assert
        Assert.False(second);
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Equal(first.Number, record.Attempts);
        Assert.Equal(first.Due, record.NextAttempt);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_OperationThatIsNotDue_ChangesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var waiting = await PostponeAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);

        // Act
        var claimed = await claims.Store.ClaimAsync([waiting], DateTimeOffset.MaxValue, cancellationToken);

        // Assert
        Assert.False(claimed);
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Null(record.Started);
        Assert.Equal(waiting.Due, record.NextAttempt);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_ProvisionalTimeOfAStoppedWorkerReached_StartsTheNextAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var abandoned = await ClaimAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);
        claims.Clock.Now = abandoned.Due;

        // Act
        var next = await ClaimAsync(claims, abandoned, cancellationToken);

        // Assert
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Equal(2, record.Attempts);
        Assert.Equal(claims.Clock.Now, record.Started);
        Assert.Equal(next.Due, record.NextAttempt);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_OnePartOfAComponentIsHeldByAnotherAttempt_ClaimsNone(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var parts = await AcceptBatchAsync(claims.Store, 3, cancellationToken);
        var held = await ClaimAsync(claims, ScimAsyncStates.Accepted(parts[1]), cancellationToken);

        // Act
        var claimed = await claims.Store.ClaimAsync(
            [ScimAsyncStates.Accepted(parts[0]), held, ScimAsyncStates.Accepted(parts[2])],
            DateTimeOffset.MaxValue,
            cancellationToken);

        // Assert
        Assert.False(claimed);
        var first = await FindAsync(claims.Store, parts[0], cancellationToken);
        var second = await FindAsync(claims.Store, parts[1], cancellationToken);
        var third = await FindAsync(claims.Store, parts[2], cancellationToken);
        Assert.Equal((0, 1, 0), (first.Attempts, second.Attempts, third.Attempts));
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_OtherPartOfAComponentOnlyWaits_ClaimsBoth(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var parts = await AcceptBatchAsync(claims.Store, 2, cancellationToken);
        var waiting = await PostponeAsync(claims, ScimAsyncStates.Accepted(parts[1]), cancellationToken);
        var provisional = claims.Clock.Now + AttemptWindow;

        // Act
        var claimed = await claims.Store.ClaimAsync(
            [ScimAsyncStates.Accepted(parts[0]), waiting],
            provisional,
            cancellationToken);

        // Assert
        Assert.True(claimed);
        var picked = await FindAsync(claims.Store, parts[0], cancellationToken);
        var other = await FindAsync(claims.Store, parts[1], cancellationToken);
        Assert.Equal((1, provisional), (picked.Attempts, picked.NextAttempt));
        Assert.Equal((2, provisional), (other.Attempts, other.NextAttempt));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReleaseClaimAsync_CurrentClaim_WaitsForTheGivenTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var claim = await ClaimAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);
        var due = claims.Clock.Now + TimeSpan.FromSeconds(5);

        // Act
        await claims.Store.ReleaseClaimAsync(claim, due, cancellationToken);

        // Assert
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Null(record.Started);
        Assert.Equal((1, due), (record.Attempts, record.NextAttempt));
        Assert.Equal(
            new ScimAsyncBacklog(1, 0, 0),
            await claims.Store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReleaseClaimAsync_OlderOfTwoClaims_LeavesTheNewerClaimAndItsTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var older = await ClaimAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);
        claims.Clock.Now = older.Due;
        var newer = await ClaimAsync(claims, older, cancellationToken);

        // Act
        await claims.Store.ReleaseClaimAsync(older, DateTimeOffset.MinValue, cancellationToken);

        // Assert
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Equal(claims.Clock.Now, record.Started);
        Assert.Equal((newer.Number, newer.Due), (record.Attempts, record.NextAttempt));
    }

    [Theory]
    [DatabaseLines]
    public async Task PostponeAsync_StateBeforeTheClaimOfAnotherWorker_ChangesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var read = ScimAsyncStates.Accepted(intent);
        var claim = await ClaimAsync(claims, read, cancellationToken);

        // Act
        await claims.Store.PostponeAsync(read, DateTimeOffset.MaxValue, cancellationToken);

        // Assert
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Equal(claims.Clock.Now, record.Started);
        Assert.Equal((claim.Number, claim.Due), (record.Attempts, record.NextAttempt));
    }

    [Theory]
    [DatabaseLines]
    public async Task PostponeAsync_AbandonedClaim_CountsTheAttemptAndReadsAsWaiting(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var abandoned = await ClaimAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);
        claims.Clock.Now = abandoned.Due;

        // Act
        var waiting = await PostponeAsync(claims, abandoned, cancellationToken);

        // Assert
        var record = await FindAsync(claims.Store, intent, cancellationToken);
        Assert.Null(record.Started);
        Assert.Equal((2, waiting.Due), (record.Attempts, record.NextAttempt));
    }

    [Theory]
    [DatabaseLines]
    public async Task FailAsync_StateBeforeTheClaimOfAnotherWorker_RecordsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var read = ScimAsyncStates.Accepted(intent);
        await ClaimAsync(claims, read, cancellationToken);

        // Act
        var recorded = await FailAsync(claims, read, cancellationToken);

        // Assert
        Assert.False(recorded);
        Assert.Null((await FindAsync(claims.Store, intent, cancellationToken)).Completed);
    }

    [Theory]
    [DatabaseLines]
    public async Task FailAsync_CurrentClaim_CompletesTheOperationOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var claim = await ClaimAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);

        // Act
        var first = await FailAsync(claims, claim, cancellationToken);
        var second = await FailAsync(claims, claim, cancellationToken);

        // Assert
        Assert.True(first);
        Assert.False(second);
        Assert.Equal(claims.Clock.Now, (await FindAsync(claims.Store, intent, cancellationToken)).Completed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_CompletedOperation_ChangesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        await FailAsync(claims, ScimAsyncStates.Accepted(intent), cancellationToken);

        // Act
        var claimed = await claims.Store.ClaimAsync(
            [ScimAsyncStates.Accepted(intent)],
            DateTimeOffset.MaxValue,
            cancellationToken);

        // Assert
        Assert.False(claimed);
        Assert.Equal(0, (await FindAsync(claims.Store, intent, cancellationToken)).Attempts);
    }
}
