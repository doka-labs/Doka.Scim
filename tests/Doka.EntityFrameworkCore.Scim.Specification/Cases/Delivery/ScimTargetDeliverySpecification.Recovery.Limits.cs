namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairNeverProved_StopsAtTheAttemptLimitWithTheIncidentOpen(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        line.Repairs.Respond = (_, _) => Task.FromResult<ScimRepairProof?>(null);
        await line.ArrangeBlockedDeactivationAsync();

        // Act
        await line.DispatchRepeatedlyAsync(8);

        // Assert
        var status = await line.InspectAsync((await line.ReadMessageAsync()).Id);
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal(5, line.Repairs.Requests.Count);
        Assert.Equal(
            ("Blocked", "target-proof-missing", 5),
            (status.State, status.RecoveryObstacle, status.RecoveryAttempts));

        Assert.Equal((false, null, null), (recovery.Pending, recovery.Finished, recovery.Cleared));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RepairNeverProved_StopsAtTheEndOfItsBudget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { Budget = TimeSpan.FromSeconds(15) });

        line.Repairs.Respond = (_, _) => Task.FromResult<ScimRepairProof?>(null);
        await line.ArrangeBlockedDeactivationAsync();

        // Act
        await line.DispatchRepeatedlyAsync(5);

        // Assert
        Assert.Equal(2, line.Repairs.Requests.Count);
        Assert.False((await line.ReadRecoveryAsync()).Pending);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecondWorkerWhileARepairRuns_StartsNoSecondRepair(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        line.Repairs.Respond = async (request, cancellationToken) =>
        {
            started.TrySetResult();
            await busy.Task.WaitAsync(cancellationToken);

            return Repairs.Prove(request);
        };

        var leading = line
            .Worker(line.Open())
            .DispatchAsync(TestCancellationToken);

        await started.Task.WaitAsync(TestCancellationToken);

        // Act
        await line
            .Worker(line.Open())
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Single(line.Repairs.Requests);
        busy.SetResult();
        await leading;
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MessageStagedDuringTheRepair_KeepsTheIncidentOpen(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        var id = await line.ArrangeBlockedDeactivationAsync();
        line.Repairs.Respond = DeleteDuringTheRepair(line, id);

        // Act
        await line
            .Worker(line.Open())
            .DispatchAsync(TestCancellationToken);

        // Assert
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal((null, "target-proof-mismatch"), (recovery.Cleared, recovery.LastObstacle));
        Assert.Equal(ScimDeliveryState.Blocked, (await line.ReadMessageAsync()).State);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ProofOfAnotherRecovery_KeepsTheIncidentOpen(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        line.Repairs.Respond = (request, _) => Task.FromResult<ScimRepairProof?>(
            Repairs.Prove(request) with { RecoveryId = "another" });

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal((null, "target-proof-mismatch"), (recovery.Finished, recovery.LastObstacle));
        Assert.DoesNotContain(line.Notices.Items, notice => notice.Stage == ScimIncidentStage.Cleared);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TargetRevisionNewerThanTheRepairedEffect_KeepsTheIncidentOpen(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        line.Repairs.Respond = (request, _) => Task.FromResult<ScimRepairProof?>(
            Repairs.Prove(request) with { AppliedResourceRevision = request.Last.ResourceRevision + 1 });

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal((null, "target-proof-mismatch"), (recovery.Finished, recovery.LastObstacle));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RecoveryApprovedUnderAnEarlierPolicy_WaitsForANewApproval(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();
        var message = await line.ReadMessageAsync();
        await line
            .Worker()
            .RequestRecoveryAsync(Scope, message.Id, ScimRepairMethod.Reconcile, TestCancellationToken);

        var worker = await ChangePolicyAsync(line, line.Options with { PolicyRevision = "2" });

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Empty(line.Repairs.Requests);
        Assert.True(
            await worker.RequestRecoveryAsync(Scope, message.Id, ScimRepairMethod.Reconcile, TestCancellationToken));
    }

    private static Func<ScimRepairRequest, CancellationToken, Task<ScimRepairProof?>> DeleteDuringTheRepair(
        DeliveryLine line,
        string id
    ) => async (request, _) =>
    {
        await line.DeleteUserAsync(id);

        return Repairs.Prove(request);
    };
}
