namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TransientFailuresWithinTheBudget_BlocksAfterTheFifthAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Transient);

        // Act
        var progress = await line.DispatchRepeatedlyAsync(6);

        // Assert
        Assert.Equal(
            [
                ScimDeliveryProgress.Retrying,
                ScimDeliveryProgress.Retrying,
                ScimDeliveryProgress.Retrying,
                ScimDeliveryProgress.Retrying,
                ScimDeliveryProgress.Blocked,
                ScimDeliveryProgress.Idle,
            ],
            progress);

        Assert.Equal(5, line.Receiver.Calls.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_UnknownOutcomesOfASafeReplay_StayUnknownAfterTheFifthAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Unknown);

        // Act
        await line.DispatchRepeatedlyAsync(7);

        // Assert
        var message = await line.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Unknown, true, 5), (message.State, message.Uncertain, message.Attempts));
        Assert.Equal(5, line.Receiver.Calls.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepeatedTransientFailures_DoublesTheDelayUpToItsCap(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                Attempts = 6,
                Backoff = TimeSpan.FromSeconds(1),
                MaximumBackoff = TimeSpan.FromSeconds(4),
            });

        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Transient);

        // Act
        // WHY: The delays of one message are one sequence; each needs its own worker pass.
        var delays = new List<double>();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            delays.Add(await MeasureDelayAsync(line));
        }

        // Assert
        Assert.Collection(
            delays,
            delay => Assert.InRange(delay, 0.5, 1),
            delay => Assert.InRange(delay, 1, 2),
            delay => Assert.InRange(delay, 2, 4),
            delay => Assert.InRange(delay, 2, 4),
            delay => Assert.InRange(delay, 2, 4));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ReceiverNamesALongerDelay_WaitsForThatDelay(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Transient, TimeSpan.FromSeconds(50));

        // Act
        var delay = await MeasureDelayAsync(line);

        // Assert
        Assert.Equal(50, delay);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RestartBeforeEveryAttempt_KeepsTheAttemptLimit(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Transient);

        // Act
        // WHY: Every pass belongs to a new worker process on its own connection.
        for (var process = 1; process <= 7; process++)
        {
            await line
                .Worker(line.Open())
                .DispatchAsync(TestCancellationToken);

            line.Clock.Advance(DeliveryLine.LongestDefaultDelay);
        }

        // Assert
        var message = await line.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, 5), (message.State, message.Attempts));
        Assert.Equal(5, line.Receiver.Calls.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ParallelismOfTwo_DeliversBesideABusyReceiver(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { Parallelism = 2 });

        await line.CreateUserAsync("alice");
        await line.CreateUserAsync("bob");
        var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receiver = line.Receiver;
        receiver.Respond = async (_, cancellationToken) =>
        {
            if (receiver.Calls.Count == 1)
            {
                await busy.Task.WaitAsync(cancellationToken);
            }

            return new ScimTargetResult(ScimTargetOutcome.Confirmed);
        };

        var leading = line
            .Worker(line.Open())
            .DispatchAsync(TestCancellationToken);

        await line.Receiver.Started.Task.WaitAsync(TestCancellationToken);

        // Act
        var beside = await line
            .Worker(line.Open())
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal((false, ScimDeliveryProgress.Confirmed), (leading.IsCompleted, beside));
        busy.SetResult();
        await leading;
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AttemptLimitLoweredBelowTheStartedAttempts_BlocksWithoutAnotherAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Transient);
        await line.DispatchRepeatedlyAsync(2);
        var worker = await ChangePolicyAsync(
            line,
            new ScimDeliveryOptions
            {
                Attempts = 2,
                PolicyRevision = "2",
            });

        // Act
        var progress = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var message = await line.ReadMessageAsync();
        Assert.Equal(
            (ScimDeliveryProgress.Blocked, ScimDeliveryState.Blocked, "budget", 2),
            (progress, message.State, message.OutcomeReason, line.Receiver.Calls.Count));
    }

    /// <summary>Runs one failing attempt, returns the seconds until the next one and waits for it.</summary>
    private static async Task<double> MeasureDelayAsync(
        DeliveryLine line
    )
    {
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        var delay = TimeSpan.FromTicks(
            (await line.ReadMessageAsync()).Due
            - line.Clock.GetUtcNow()
                .UtcTicks);

        line.Clock.Advance(delay);

        return delay.TotalSeconds;
    }
}
