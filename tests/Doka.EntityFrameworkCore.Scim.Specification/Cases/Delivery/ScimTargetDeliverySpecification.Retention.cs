namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DefaultHistoryRetentionNotYetReached_KeepsTheConfirmedRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeConfirmedTwiceAsync(line);
        line.Clock.Advance(TimeSpan.FromDays(89) - TimeSpan.FromTicks(1));

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(2, await line.CountMessagesAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DefaultHistoryRetentionReached_RemovesTheRecordFromItsOwnConfirmation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeConfirmedTwiceAsync(line);
        line.Clock.Advance(TimeSpan.FromDays(89));

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            2,
            (await line
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Sequence);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DefaultRetiredRetentionNotYetReached_KeepsTheRetiredRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        line.Clock.Advance(TimeSpan.FromDays(90) - TimeSpan.FromTicks(1));

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryState.Superseded, (await line.ReadMessageAsync()).State);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DefaultRetiredRetentionReached_RemovesTheRetiredRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        line.Clock.Advance(TimeSpan.FromDays(90));

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(0, await line.CountMessagesAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_UnfinishedMessagesPastEveryRetention_KeepsStateAndPayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, safeReplay: false);
        var alice = await line.CreateUserAsync("alice");
        await line.CreateUserAsync("bob");
        await line.DeleteUserAsync(alice);
        line.Receiver.Respond = (operation, _) => Task.FromResult(
            new ScimTargetResult(
                operation.ResourceId == alice
                    ? ScimTargetOutcome.Permanent
                    : ScimTargetOutcome.Unknown));

        line.Repairs.Respond = (_, _) => Task.FromResult<ScimRepairProof?>(null);
        await line.DispatchRepeatedlyAsync(8);
        line.Clock.Advance(TimeSpan.FromDays(365));

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var messages = await line
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .ToListAsync(TestCancellationToken);

        Assert.Equal(
            [ScimDeliveryState.Pending, ScimDeliveryState.Blocked, ScimDeliveryState.Unknown],
            messages
                .Select(message => message.State)
                .Order()
                .ToArray());

        Assert.All(messages, message => Assert.NotNull(message.Payload));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MaximumAgeReachedAfterARetryAndARestart_CountsFromTheCreation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { MaximumAge = TimeSpan.FromMinutes(1) });

        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Transient);
        await line.DispatchRepeatedlyAsync(2);
        line.Clock.Advance(TimeSpan.FromSeconds(40));

        // Act
        await line
            .Worker(line.Open())
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(("maximum-age", 2), ((await line.ReadMessageAsync()).OutcomeReason, line.Receiver.Calls.Count));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task DispatchAsync_MaximumAgeReachedAfterAnAttempt_KeepsAnUncertainOutcomeUnknown(
        int databaseLevel,
        int efLevel,
        bool uncertain
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                AutomaticRecovery = false,
                MaximumAge = TimeSpan.FromMinutes(1),
            });

        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(
            uncertain
                ? ScimTargetOutcome.Unknown
                : ScimTargetOutcome.Transient);

        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        var waiting = (await line.ReadMessageAsync()).State;
        line.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var message = await line.ReadMessageAsync();
        Assert.Equal(ScimDeliveryState.Pending, waiting);
        Assert.Equal(
            (uncertain
                ? ScimDeliveryState.Unknown
                : ScimDeliveryState.Blocked, "maximum-age", 1),
            (message.State, message.OutcomeReason, line.Receiver.Calls.Count));
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_RetriedMessage_ReturnsEveryTransitionInOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Unknown);
        await line.DispatchRepeatedlyAsync(1);
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Confirmed);
        await line.DispatchRepeatedlyAsync(1);

        // Act
        var status = await line.InspectAsync((await line.ReadMessageAsync()).Id);

        // Assert
        Assert.Equal(
            [
                ("Pending", 0, null, false),
                ("Claimed", 1, null, false),
                ("Pending", 1, "unknown", true),
                ("Claimed", 2, "unknown", true),
                ("Confirmed", 2, null, false),
            ],
            status
                .Transitions
                .Select(step => (step.State, step.Attempts, step.Reason, step.OutcomeUncertain))
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_RepairedMessage_KeepsTheFailureBeforeTheRetirement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        line.Clock.Advance(TimeSpan.FromSeconds(1));
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Act
        var status = await line.InspectAsync((await line.ReadMessageAsync()).Id);

        // Assert
        Assert.Equal(
            ["Pending", "Claimed", "Blocked", "Superseded"],
            status
                .Transitions
                .Select(step => step.State)
                .ToArray());

        Assert.Equal(TimeSpan.FromSeconds(1), status.Transitions[3].Occurred - status.Transitions[2].Occurred);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_HistoryRemoved_RemovesTheTransitionsWithTheMessage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, ShortHistory);
        await ArrangeDueHistoryAsync(line);

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.False(
            await line
                .Db
                .Set<ScimDeliveryTransitionRecord>()
                .AnyAsync(TestCancellationToken));
    }

    /// <summary>Confirms the creation of a user and, one day later, its deletion.</summary>
    private static async Task ArrangeConfirmedTwiceAsync(
        DeliveryLine line
    )
    {
        var id = await line.CreateUserAsync("alice");
        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        line.Clock.Advance(TimeSpan.FromDays(1));
        await line.DeleteUserAsync(id);
        await worker.DispatchAsync(TestCancellationToken);
    }
}
