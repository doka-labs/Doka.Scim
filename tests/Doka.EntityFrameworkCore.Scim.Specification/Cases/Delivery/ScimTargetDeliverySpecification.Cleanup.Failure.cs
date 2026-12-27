namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    private static ScimDeliveryOptions ShortHistory => new() { HistoryRetention = TimeSpan.FromDays(1) };

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CleanupFails_StillDeliversTheNextMessage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, ShortHistory);
        await ArrangeDueHistoryAsync(line);
        await line.CreateUserAsync("bob");

        // Act
        var progress = await line
            .Worker(line.Open(new FailingCleanup()))
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CleanupFails_LogsTheTargetWithoutTheErrorText(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, ShortHistory);
        await ArrangeDueHistoryAsync(line);

        // Act
        await line
            .Worker(line.Open(new FailingCleanup()))
            .DispatchAsync(TestCancellationToken);

        // Assert
        var text = Assert.Single(line.Log.Texts(1121));
        Assert.Contains("messages for target app mapping account", text, StringComparison.Ordinal);
        Assert.DoesNotContain(FailingCleanup.Text, text, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CleanupOfTheReceiverFails_StillDeliversAndLogsThePart(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice");
        var worker = new EfScimDeliveryDispatcher<TestDb>(
            line.Sandbox.Store(line.Db, line.Profile),
            ScimDeliveryRoute.From(line.Profile),
            line.Receiver,
            line.Clock,
            line.Options,
            receiverCleanup: new ScimReceiverCleanup(
                _ => throw new InvalidOperationException(FailingCleanup.Text),
                (_, _, _) => Task.CompletedTask));

        // Act
        var progress = await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Contains("receiver for target app", Assert.Single(line.Log.Texts(1121)), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadCleanupBacklogAsync_AfterAFailedCleanup_CountsTheDueRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, ShortHistory);
        await ArrangeDueHistoryAsync(line);
        await line
            .Worker(line.Open(new FailingCleanup()))
            .DispatchAsync(TestCancellationToken);

        // Act
        var backlog = await line
            .Worker()
            .ReadCleanupBacklogAsync(TestCancellationToken);

        // Assert
        Assert.Equal(new ScimDeliveryCleanupBacklog(0, 1), backlog);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AfterAFailedCleanup_RemovesTheDueRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, ShortHistory);
        await ArrangeDueHistoryAsync(line);
        var worker = line.Worker();
        await line
            .Worker(line.Open(new FailingCleanup()))
            .DispatchAsync(TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(new ScimDeliveryCleanupBacklog(0, 0), await worker.ReadCleanupBacklogAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadCleanupBacklogAsync_ValuesPastTheirRetention_CountsTheDuePayload(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { PayloadRetention = TimeSpan.FromDays(1) });

        await ArrangeDueHistoryAsync(line);

        // Act
        var backlog = await line
            .Worker()
            .ReadCleanupBacklogAsync(TestCancellationToken);

        // Assert
        Assert.Equal(new ScimDeliveryCleanupBacklog(1, 0), backlog);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_HistoryRetentionShortened_RemovesTheExistingRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeDueHistoryAsync(line);
        var worker = await ChangePolicyAsync(line, ShortHistory with { PolicyRevision = "2" });

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.False(
            await line
                .Db
                .Set<ScimDeliveryMessage>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_HistoryRetentionExtended_KeepsTheExistingRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, ShortHistory);
        await ArrangeDueHistoryAsync(line);
        var worker = await ChangePolicyAsync(
            line,
            new ScimDeliveryOptions
            {
                HistoryRetention = TimeSpan.FromDays(2),
                PolicyRevision = "2",
            });

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryState.Confirmed, (await line.ReadMessageAsync()).State);
    }

    /// <summary>Confirms one message and lets one day pass, the shortest retention of these cases.</summary>
    private static async Task ArrangeDueHistoryAsync(
        DeliveryLine line
    )
    {
        await line.CreateUserAsync("alice");
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        line.Clock.Advance(TimeSpan.FromDays(1));
    }

    /// <summary>Activates a changed policy and returns its worker.</summary>
    private static async Task<EfScimDeliveryDispatcher<TestDb>> ChangePolicyAsync(
        DeliveryLine line,
        ScimDeliveryOptions options
    )
    {
        var previous = line.Options.PolicyRevision;
        line.Options = options;
        var worker = line.Worker();
        if (!await worker.ActivatePolicyAsync(Scope, previous, (_, _, _, _) => true, null, TestCancellationToken))
        {
            throw new InvalidOperationException("The changed delivery policy was not activated.");
        }

        return worker;
    }

    /// <summary>Fails every removal of a delivery message, as a broken cleanup would.</summary>
    private sealed class FailingCleanup : DbCommandInterceptor
    {
        internal const string Text = "Injected cleanup failure.";

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Refuse(command);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Refuse(command);

            return ValueTask.FromResult(result);
        }

        private static void Refuse(
            DbCommand command
        )
        {
            if (command.CommandText.Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("ScimDeliveryMessages", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(Text);
            }
        }
    }
}
