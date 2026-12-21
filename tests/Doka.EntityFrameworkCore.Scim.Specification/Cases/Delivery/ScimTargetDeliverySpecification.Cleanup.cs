namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    // WHY: The cleanup removes the history of a retired message only while its stream has no open incident. The
    // recovery request opens one on the same recovery row without sharing a row with the cleanup, so the request is
    // held at its update of that row and the dispatch decides while the incident is still uncommitted.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CleanupRacingAnIncidentOfTheSameStream_KeepsTheRetiredHistory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await RecoveryRig.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        var worker = await ArrangeCancelledExpiredMessageAsync(rig, TestCancellationToken);
        await worker.DispatchAsync(TestCancellationToken);
        var retired = await ReadSingleMessageAsync(rig.Db, TestCancellationToken);
        var sensitive = await ArrangeBlockedDeletionAsync(rig, retired, TestCancellationToken);
        rig.Sandbox.Clock.Advance(TimeSpan.FromMinutes(5));
        var gate = new ScimDecisionGate();
        var hold = new ScimCommandHold(
            command => ScimDecisionGate.IsStatement(command, "UPDATE", "ScimDeliveryRecoveries"),
            gate,
            ScimDecisionGate.HasLockingReads(rig.Database));

        await using var first = rig.Sandbox.OpenSeparate(gate, hold);
        await using var second = rig.Sandbox.OpenSeparate(gate, hold);
        hold.Start();
        var leading = rig
            .Dispatcher(first, Expiry())
            .RequestRecoveryAsync(Scope, sensitive, ScimRepairMethod.Cancel, TestCancellationToken);

        await Task
            .WhenAny(hold.Holding, leading)
            .WaitAsync(TestCancellationToken);

        RequireHeld(hold, leading);

        // Act
        var racing = rig
            .Dispatcher(second, Expiry())
            .DispatchAsync(TestCancellationToken);

        await ScimLockWait.BlockedOrDoneAsync(rig.Db, racing, TestCancellationToken);
        gate.Reach();
        await leading;
        await racing;

        // Assert
        await using var observer = rig.Sandbox.Open();
        Assert.True(
            await observer
                .Set<ScimRecoveryRecord>()
                .AnyAsync(record => record.IncidentId != null && record.Cleared == null, TestCancellationToken));

        Assert.True(
            await observer
                .Set<ScimDeliveryMessage>()
                .AnyAsync(message => message.Id == retired.Id, TestCancellationToken));
    }

    /// <summary>Fails the arrangement when the first unit ended before it reached its held update.</summary>
    private static void RequireHeld(
        ScimCommandHold hold,
        Task<bool> leading
    )
    {
        if (!hold.Holding.IsCompleted)
        {
            throw new InvalidOperationException(
                "The recovery request ended before its update of the recovery row: "
                + leading.Status
                + " "
                + (leading.IsCompletedSuccessfully
                    ? leading.Result.ToString()
                    : leading.Exception?.GetBaseException()
                        .Message));
        }
    }

    /// <summary>
    /// Deletes the user of the retired message, so its stream gains an access-sensitive message, blocks that message
    /// and keeps the recovery of the retired message open as the recovery of the stream; returns the blocked id.
    /// </summary>
    private static async Task<string> ArrangeBlockedDeletionAsync(
        RecoveryRig rig,
        ScimDeliveryMessage retired,
        CancellationToken cancellationToken
    )
    {
        var user = (await ReadSingleMessageAsync(rig.Db, cancellationToken)).ResourceId;
        await rig
            .Sandbox
            .Store(rig.Db, CreateProfile())
            .DeleteAsync(Scope, ScimIdentityResourceTypes.User, user, null, cancellationToken);

        var deletion = await rig
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .Where(message => message.Id != retired.Id)
            .Select(message => message.Id)
            .SingleAsync(cancellationToken);

        await rig
            .Db
            .Set<ScimDeliveryMessage>()
            .Where(message => message.Id == deletion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(message => message.State, ScimDeliveryState.Blocked)
                    .SetProperty(message => message.Impact, ScimTargetImpact.Deactivate),
                cancellationToken);

        await rig
            .Db
            .Set<ScimDeliveryStreamRecord>()
            .Where(stream => stream.Id == retired.Stream)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(stream => stream.RecoveryId, retired.RecoveryId),
                cancellationToken);

        await rig
            .Db
            .Set<ScimRecoveryRecord>()
            .Where(record => record.Id == retired.RecoveryId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(record => record.Finished, (long?)null),
                cancellationToken);

        return deletion;
    }
}
