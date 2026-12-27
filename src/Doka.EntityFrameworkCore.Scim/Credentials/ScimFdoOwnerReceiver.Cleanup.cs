namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimFdoOwnerReceiver<TContext>
{
    private const int CleanupBatch = 100;

    /// <summary>
    ///     Transfers of this route. The indexes on pipeline with expiry and with end serve the cleanup.
    /// </summary>
    private IQueryable<ScimFdoTransferRecord> Transfers => _writer
        .Context
        .Set<ScimFdoTransferRecord>()
        .AsTracking()
        .Where(row => row.Pipeline == _route.Pipeline);

    /// <summary>Operations of this route whose voucher the Device gave up before the transfer ended.</summary>
    internal IQueryable<string> WithdrawnOperations => Transfers
        .Where(row => row.Withdrawn && row.EndedTicks == null)
        .Select(row => row.OperationId);

    /// <summary>
    ///     Messages of this route whose delivery can still continue. The index on pipeline, state and due time serves
    ///     the query.
    /// </summary>
    private IQueryable<ScimDeliveryMessage> OpenMessages => _writer
        .Context
        .Set<ScimDeliveryMessage>()
        .Where(message => message.Pipeline == _route.Pipeline
            && (message.State == ScimDeliveryState.Pending
                || message.State == ScimDeliveryState.Claimed
                || message.State == ScimDeliveryState.Blocked
                || message.State == ScimDeliveryState.Unknown));

    /// <summary>
    ///     The cleanup for the dispatcher, which runs it only while the policy of its worker is the active one.
    /// </summary>
    internal ScimReceiverCleanup Cleanup => new(DueOperations, CleanAsync);

    /// <summary>Operations of the next transfer of each selection; none means that a pass has nothing to do.</summary>
    private IQueryable<string> DueOperations(
        long now
    ) => Expired(now)
        .Take(1)
        .Select(row => row.OperationId)
        .Concat(
            Settled()
                .Take(1)
                .Select(row => row.OperationId))
        .Concat(
            Obsolete(now)
                .Take(1)
                .Select(row => row.OperationId));

    /// <summary>
    ///     Erases expired voucher copies, ends the transfers whose delivery is settled and removes ended transfers
    ///     after their retention. A pass handles one bounded batch over all three, and the next pass continues.
    /// </summary>
    private async Task CleanAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var expired = await ReadBatchAsync(Expired(now), cancellationToken)
            .ConfigureAwait(false);

        var settled = await ReadBatchAsync(Settled(), cancellationToken)
            .ConfigureAwait(false);

        var obsolete = await ReadBatchAsync(Obsolete(now), cancellationToken)
            .ConfigureAwait(false);

        var batch = Share(expired, settled, obsolete);
        var ended = settled
            .Where(batch.Contains)
            .ToArray();

        // WHY: An expired copy keeps that reason also when its delivery is settled in the same pass.
        var erased = expired
            .Where(batch.Contains)
            .ToArray();

        foreach (var row in erased)
        {
            row.Erase(ScimFdoTransferReasons.Expired);
        }

        await EndAsync(ended, now, cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in erased.Union(ended))
        {
            row.Revision++;
            session.Approve(_writer.Context.Entry(row));
        }

        foreach (var row in obsolete.Where(batch.Contains))
        {
            session.Approve(_writer.Context.Remove(row));
        }
    }

    // WHY: The selections take turns. With a fixed order, a steady backlog of the first would keep the others waiting.
    /// <summary>Shares one batch between the selections; a transfer in two of them counts once.</summary>
    private static HashSet<ScimFdoTransferRecord> Share(
        params ScimFdoTransferRecord[][] selections
    ) => selections
        .SelectMany(rows => rows.Select((row, position) => (Row: row, Position: position)))
        .OrderBy(item => item.Position)
        .Select(item => item.Row)
        .Distinct()
        .Take(CleanupBatch)
        .ToHashSet();

    private static Task<ScimFdoTransferRecord[]> ReadBatchAsync(
        IQueryable<ScimFdoTransferRecord> rows,
        CancellationToken cancellationToken
    ) => rows
        .Take(CleanupBatch)
        .ToArrayAsync(cancellationToken);

    /// <summary>Transfers that still hold a voucher copy after its deadline.</summary>
    private IQueryable<ScimFdoTransferRecord> Expired(
        long now
    ) => Transfers
        .Where(row => row.Envelope != null && row.ExpiresTicks <= now)
        .OrderBy(row => row.ExpiresTicks);

    /// <summary>Transfers whose message was reconciled, superseded or cancelled outside this receiver.</summary>
    private IQueryable<ScimFdoTransferRecord> Settled() => Transfers
        .Where(row => row.EndedTicks == null
            && !OpenMessages.Any(message => message.OperationId == row.OperationId))
        .OrderBy(row => row.ExpiresTicks);

    /// <summary>Ended transfers past the retention of this route.</summary>
    private IQueryable<ScimFdoTransferRecord> Obsolete(
        long now
    )
    {
        var cutoff = now - Math.Min(now, _route.CompletedRetention.Ticks);

        // WHY: Retain cross-operation evidence while an outbox message can still need it after crash recovery.
        return Transfers
            .Where(row => row.EndedTicks <= cutoff
                && !OpenMessages.Any(message => message.OperationId == row.OperationId))
            .OrderBy(row => row.EndedTicks);
    }

    /// <summary>Ends settled transfers with the outcome of their message.</summary>
    private async Task EndAsync(
        ScimFdoTransferRecord[] settled,
        long now,
        CancellationToken cancellationToken
    )
    {
        if (settled.Length == 0)
        {
            return;
        }

        var operations = settled
            .Select(row => row.OperationId)
            .ToArray();

        var outcomes = await _writer
            .Context
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .Where(message => message.Pipeline == _route.Pipeline && operations.Contains(message.OperationId))
            .Select(message => new
            {
                message.OperationId,
                message.State,
                message.Finished,
                message.EvidenceId,
            })
            .ToDictionaryAsync(message => message.OperationId, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in settled)
        {
            // WHY: A message leaves the store only after its own retention, so a transfer without a message is over.
            var outcome = outcomes.GetValueOrDefault(row.OperationId);
            row.EndedTicks = outcome?.Finished ?? now;
            if (outcome?.State == ScimDeliveryState.Confirmed)
            {
                row.ConfirmedTicks = row.EndedTicks;
                row.EvidenceId = outcome.EvidenceId;
                row.Erase(ScimFdoTransferReasons.Reconciled);
            }
            else
            {
                row.Erase(ScimFdoTransferReasons.Retired);
            }
        }
    }
}
