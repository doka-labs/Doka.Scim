using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: Beyond the retry lifetime a Bulk part no longer has to wait for an earlier one without a grant. Finding out
// whether it still has to must neither hold independent work up nor be held up by it.
public abstract partial class ScimAsyncRetrySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_FortyOverduePartsBehindAClaimedOne_CompletesALaterRequestInTheSamePass(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, ShortLifetime);
        await lab.AcceptBulkAsync(
            Enumerable
                .Range(0, 41)
                .Select(index => ScimAsyncRetryLab.BulkUser(FormattableString.Invariant($"part-{index}"))),
            cancellationToken);

        var claimed = lab.Statements.HoldTheNextClaim();
        var running = lab
            .Worker()
            .RunPassAsync(cancellationToken);

        await claimed.ReachedByAsync(running);
        lab.Clock.Now += lab.Options.RetryLifetime;
        var due = await lab.AcceptUserAsync("due", cancellationToken);

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        var status = await lab.StatusAsync(due, cancellationToken);
        claimed.Open();
        await running;

        // Assert
        Assert.Equal(201, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_FortyDueRequestsBeforeAnOverduePart_CompletesThePartInTheSamePass(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, ShortLifetime);
        var stored = await lab.AcceptUserAsync("stored", cancellationToken);
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        var user = (await lab.ReadAsync(stored, cancellationToken)).Intent.SubjectId;
        for (var index = 0; index < 40; index++)
        {
            await lab.AcceptUserAsync(FormattableString.Invariant($"due-{index}"), cancellationToken);
        }

        lab.Clock.Now += TimeSpan.FromTicks(1);
        var directory = await lab.AcceptBulkAsync(
            [ScimAsyncRetryLab.BulkReplacement(user, "earlier"), ScimAsyncRetryLab.BulkRename(user, "later")],
            cancellationToken);

        lab.Authority.WithheldMethod = "PUT";
        lab.Clock.Now += lab.Options.RetryLifetime;

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal(
            200,
            await lab.StatusAsync(ScimSecurityEvents.BulkTransaction(directory, 1), cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_NoGrantForMutuallyDependentPartsBeyondTheRetryLifetime_KeepsWaitingLonger(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken, ShortLifetime);
        lab.Jitter = 1;
        lab.Authority.CanRestore = _ => Task.FromResult(false);
        var directory = await lab.AcceptBulkAsync(
            [ScimAsyncRetryLab.BulkUser("ada", "bob"), ScimAsyncRetryLab.BulkUser("bob", "ada")],
            cancellationToken);

        // Act
        var waits = await WaitsAsync(
            lab,
            ScimSecurityEvents.BulkTransaction(directory, 0),
            5,
            cancellationToken);

        // Assert
        Assert.Equal([5, 2, 20, 40, 80], waits);
        Assert.Null(await lab.StatusAsync(ScimSecurityEvents.BulkTransaction(directory, 0), cancellationToken));
        Assert.Null(await lab.StatusAsync(ScimSecurityEvents.BulkTransaction(directory, 1), cancellationToken));
    }
}
