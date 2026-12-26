namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_HttpClientOfTheReceiverTimesOut_RecordsTheUnknownOutcome(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, safeReplay: false);
        await line.CreateUserAsync("alice");
        line.Receiver.Respond = async (_, cancellationToken) =>
        {
            await RequestUntilTimeoutAsync(cancellationToken);

            return new ScimTargetResult(ScimTargetOutcome.Confirmed);
        };

        // Act
        var progress = await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var message = await line.ReadMessageAsync();
        Assert.Equal(
            (ScimDeliveryProgress.Blocked, ScimDeliveryState.Unknown, "unknown"),
            (progress, message.State, message.OutcomeReason));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AuthorizationCheckTimesOut_RepeatsTheMessageWithoutAnUncertainOutcome(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, safeReplay: false);
        await line.CreateUserAsync("alice");
        line.Receiver.Authorize = async cancellationToken =>
        {
            await RequestUntilTimeoutAsync(cancellationToken);

            return true;
        };

        // Act
        var progress = await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var message = await line.ReadMessageAsync();
        Assert.Equal(
            (ScimDeliveryProgress.Retrying, ScimDeliveryState.Pending, false, "authorization-unavailable"),
            (progress, message.State, message.Uncertain, message.OutcomeReason));

        Assert.Empty(line.Receiver.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairTimesOut_RecordsTheUnconfirmedRepair(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice", active: false);
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Permanent);
        line.Repairs.Respond = async (request, cancellationToken) =>
        {
            await RequestUntilTimeoutAsync(cancellationToken);

            return Repairs.Prove(request);
        };

        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal(
            ("repair-outcome-unconfirmed", null, true),
            (recovery.LastObstacle, recovery.Claim, recovery.Pending));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentSinkTimesOut_KeepsTheNoticeOpenForItsNextAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.CreateUserAsync("alice", active: false);
        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Permanent);

        // Act
        var progress = await line
            .Worker(sink: new TimingOutSink())
            .DispatchAsync(TestCancellationToken);

        // Assert
        var notice = await line
            .Db
            .Set<ScimNoticeRecord>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Equal((null, null, 1), (notice.Accepted, notice.Claim, notice.Attempts));
    }

    /// <summary>Sends a request the server never answers, so the client ends it with its own timeout.</summary>
    private static async Task RequestUntilTimeoutAsync(
        CancellationToken cancellationToken
    )
    {
        using var response = await ScimTargetDeliveryValues.SilentClient.GetAsync(
            new Uri("https://app.example/users"),
            cancellationToken);
    }

    private sealed class TimingOutSink : IScimIncidentSink
    {
        public async Task<bool> NotifyAsync(
            ScimIncidentNotice notice,
            CancellationToken cancellationToken
        )
        {
            await RequestUntilTimeoutAsync(cancellationToken);

            return true;
        }
    }
}
