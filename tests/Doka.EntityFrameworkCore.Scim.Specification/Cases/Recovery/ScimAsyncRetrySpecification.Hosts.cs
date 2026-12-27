namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncRetrySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_OtherHostFailedAfterThisOneRead_DoesNotAttemptAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Writes.FailFor("shared");
        await lab.AcceptUserAsync("shared", cancellationToken);
        var reading = HoldTheFirstRestoration(lab, restoresAfterwards: true);
        var late = lab
            .Worker()
            .RunPassAsync(cancellationToken);

        await reading.ReachedByAsync(late);
        await lab
            .Worker()
            .RunPassAsync(cancellationToken);

        // Act
        reading.Open();
        await late;

        // Assert
        Assert.Equal(1, lab.Writes.Count("shared"));
    }

    // WHY: The late host read the operation before the other one claimed it. Its final failure must not end an attempt
    // that is running.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_StaleHostIsDeniedWhileAnotherAttemptRuns_KeepsTheSuccess(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        var transaction = await lab.AcceptUserAsync("shared", cancellationToken);
        lab.Authority.ConfirmsDenial = true;
        var reading = HoldTheFirstRestoration(lab, restoresAfterwards: false);
        var stale = lab
            .Worker()
            .RunPassAsync(cancellationToken);

        await reading.ReachedByAsync(stale);
        var claimed = lab.Statements.HoldTheNextClaim();
        var running = lab
            .Worker()
            .RunPassAsync(cancellationToken);

        await claimed.ReachedByAsync(running);

        // Act
        reading.Open();
        await stale;
        lab.Authority.CanRestore = _ => Task.FromResult(true);
        claimed.Open();
        await running;

        // Assert
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
        Assert.Equal(["shared"], await lab.UserNamesAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_SecondHostClaimedAgainAndFailed_KeepsTheLateSuccessOfTheFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        var transaction = await lab.AcceptUserAsync("shared", cancellationToken);
        var claimed = lab.Statements.HoldTheNextClaim();
        var slow = lab
            .Worker()
            .RunPassAsync(cancellationToken);

        await claimed.ReachedByAsync(slow);
        lab.Clock.Now = (await lab.ReadAsync(transaction, cancellationToken)).NextAttempt;
        lab.Writes.FailFor("shared");
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        var failures = lab.Writes.Count("shared");
        lab.Writes.FailFor();

        // Act
        claimed.Open();
        await slow;
        lab.Clock.Now += lab.Options.MaximumRetryDelay;
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Equal(1, failures);
        Assert.Equal(2, lab.Writes.Count("shared"));
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
        Assert.Equal(["shared"], await lab.UserNamesAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_StaleHostIsDeniedAfterTheSuccess_KeepsTheResult(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        var transaction = await lab.AcceptUserAsync("shared", cancellationToken);
        lab.Authority.ConfirmsDenial = true;
        var reading = HoldTheFirstRestoration(lab, restoresAfterwards: true);
        var stale = lab
            .Worker()
            .RunPassAsync(cancellationToken);

        await reading.ReachedByAsync(stale);
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        lab.Writes.FailFor("shared");

        // Act
        reading.Open();
        await stale;

        // Assert
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
        Assert.Equal(1, lab.Writes.Count("shared"));
    }

    // WHY: A stopped worker leaves its claim behind. The operation returns when no attempt of it can be running any
    // more: after the write budget and the first window.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_WorkerStoppedAfterItsClaim_AttemptsAgainAtTheProvisionalTime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartAsync(databaseLevel, efLevel, cancellationToken);
        lab.Jitter = 1;
        var transaction = await lab.AcceptUserAsync("shared", cancellationToken);
        await StopAfterTheClaimAsync(lab, cancellationToken);
        var provisional = ScimAsyncRetryLab.RetryClock.Start + ScimAsyncRetryLab.WriteBudget + lab.Options.RetryDelay;

        lab.Clock.Now = provisional - TimeSpan.FromTicks(1);
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);
        var before = await lab.StatusAsync(transaction, cancellationToken);
        lab.Clock.Now = provisional;

        // Act
        await RunPassesAsync(lab.Worker(), 1, cancellationToken);

        // Assert
        Assert.Null(before);
        Assert.Equal(201, await lab.StatusAsync(transaction, cancellationToken));
        Assert.Equal(1, lab.Writes.Count("shared"));
        Assert.Equal(1, await lab.EventsAsync(transaction, cancellationToken));
    }

    /// <summary>Stops a worker between its claim and its write, so that it can no longer withdraw the claim.</summary>
    private static async Task StopAfterTheClaimAsync(
        ScimAsyncRetryLab lab,
        CancellationToken cancellationToken
    )
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var claimed = lab.Statements.HoldTheNextClaim();
        var stopped = lab
            .Worker()
            .RunPassAsync(stop.Token);

        await claimed.ReachedByAsync(stopped);
        await stop.CancelAsync();
        claimed.Open();
        if (await Record.ExceptionAsync(() => stopped) is not OperationCanceledException)
        {
            throw new InvalidOperationException("The worker went on after its stop.");
        }
    }

    /// <summary>
    ///     Holds the worker that asks first, after it read the operation. The second one gets its caller at once; the
    ///     first one, and every later question, gets the given answer.
    /// </summary>
    private static ScimAsyncRetryLab.Gate HoldTheFirstRestoration(
        ScimAsyncRetryLab lab,
        bool restoresAfterwards
    )
    {
        var gate = new ScimAsyncRetryLab.Gate();
        var questions = 0;
        lab.Authority.CanRestore = async _ =>
        {
            var question = Interlocked.Increment(ref questions);
            if (question == 1)
            {
                await gate.PassAsync();
            }

            return question == 2 || restoresAfterwards;
        };

        return gate;
    }
}
