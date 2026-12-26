namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    private const int WithdrawalBatch = 32;

    /// <summary>Ends the withdrawn messages in units of their own, until none is next in its stream.</summary>
    /// <remarks>
    ///     WHY: The recovery maintenance reads its candidates from the database. Inside one unit it would still find a
    ///     withdrawn message pending and open an incident for it that no repair could end.
    /// </remarks>
    private async Task RetireWithdrawnAsync(
        ScimProvisioningScope scope,
        long now,
        CancellationToken cancellationToken
    )
    {
        if (_withdrawnOperations is null)
        {
            return;
        }

        int ended;
        do
        {
            ended = await RunTargetMutationAsync(
                    scope,
                    async (session, unitCancellationToken)
                        => await EnsureCurrentPolicyAsync(session, unitCancellationToken)
                            .ConfigureAwait(false)
                            ? await RetireWithdrawnBatchAsync(session, now, unitCancellationToken)
                                .ConfigureAwait(false)
                            : 0,
                    cancellationToken)
                .ConfigureAwait(false);
        } while (ended != 0);
    }

    /// <summary>
    ///     Ends the next messages of their streams whose source effect was withdrawn before the target received it, so
    ///     that a later effect of the same object is not held back.
    /// </summary>
    /// <remarks>
    ///     WHY: A message with an uncertain attempt is left to a repair, because the target may hold its effect. The
    ///     same applies to a stream with an open incident or a repair in progress.
    /// </remarks>
    private async Task<int> RetireWithdrawnBatchAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        if (_withdrawnOperations is not { } withdrawn)
        {
            return 0;
        }

        var recoveries = Context.Set<ScimRecoveryRecord>();

        // The index on pipeline, state and due time serves the message side; the streams are read by their key.
        var ended = await (from row in Context
                    .Set<ScimDeliveryMessage>()
                    .AsTracking()
                join stream in Context
                    .Set<ScimDeliveryStreamRecord>()
                    .AsTracking() on row.Stream equals stream.Id
                where row.Pipeline == _pipeline
                    && (row.State == ScimDeliveryState.Pending || row.State == ScimDeliveryState.Blocked)
                    && !row.Uncertain
                    && row.Sequence == stream.ConfirmedSequence + 1
                    && withdrawn.Contains(row.OperationId)
                    && !recoveries.Any(record => record.Id == stream.RecoveryId
                        && (record.Claim != null || record.IncidentId != null))
                orderby row.Due, row.Id
                select new
                {
                    Message = row,
                    Stream = stream,
                })
            .Take(WithdrawalBatch)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var item in ended)
        {
            if (item.Stream.RecoveryId is { } id)
            {
                var record = await recoveries
                    .AsTracking()
                    .SingleAsync(row => row.Id == id, cancellationToken)
                    .ConfigureAwait(false);

                record.Finished = now;
                record.Pending = false;
                record.LastObstacle = null;
                Change(session, record);
                item.Message.RecoveryId = id;
                item.Stream.RecoveryId = null;
            }

            item.Message.State = ScimDeliveryState.Cancelled;
            item.Message.OutcomeReason = "withdrawn";
            item.Message.Finished = now;
            if (_options.RetiredPayloadRetention == TimeSpan.Zero)
            {
                item.Message.Payload = null;
            }

            Approve(session, item.Message);
            item.Stream.ConfirmedSequence = item.Message.Sequence;
            session.Approve(Context.Entry(item.Stream));
        }

        return ended.Count;
    }
}
