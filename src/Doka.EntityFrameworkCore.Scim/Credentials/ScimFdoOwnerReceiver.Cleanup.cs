namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimFdoOwnerReceiver<TContext>
{
    private const int CleanupBatch = 100;

    /// <summary>Transfers of this route.</summary>
    private IQueryable<ScimFdoTransferRecord> Transfers => _writer
        .Context
        .Set<ScimFdoTransferRecord>()
        .AsTracking()
        .Where(row => row.Tenant == _route.Profile.Tenant
            && row.Source == _route.Profile.Source
            && row.Owner == _route.Profile.Target
            && row.Mapping == _route.Profile.Mapping);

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
        .Where(message => message.Pipeline == _pipeline
            && (message.State == ScimDeliveryState.Pending
                || message.State == ScimDeliveryState.Claimed
                || message.State == ScimDeliveryState.Blocked
                || message.State == ScimDeliveryState.Unknown));

    /// <summary>
    ///     Erases expired voucher copies, ends the transfers whose delivery is settled and removes ended transfers
    ///     after their retention. Each pass handles a bounded batch, and the next pass continues.
    /// </summary>
    internal Task<bool> CleanAsync(
        CancellationToken cancellationToken
    ) => _writer.RunReplayableMutationAsync(
        _system,
        async (session, unitCancellationToken) =>
        {
            var now = _writer.Clock.GetUtcNow();
            var changed = new HashSet<ScimFdoTransferRecord>();
            await EraseExpiredAsync(changed, now.UtcTicks, unitCancellationToken)
                .ConfigureAwait(false);

            await EndSettledAsync(changed, now.UtcTicks, unitCancellationToken)
                .ConfigureAwait(false);

            foreach (var row in changed)
            {
                row.Revision++;
                session.Approve(_writer.Context.Entry(row));
            }

            await RemoveObsoleteAsync(session, now, unitCancellationToken)
                .ConfigureAwait(false);

            return true;
        },
        cancellationToken);

    private async Task EraseExpiredAsync(
        HashSet<ScimFdoTransferRecord> changed,
        long now,
        CancellationToken cancellationToken
    )
    {
        var expired = await Transfers
            .Where(row => row.Envelope != null && row.ExpiresTicks <= now)
            .OrderBy(row => row.ExpiresTicks)
            .Take(CleanupBatch)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in expired)
        {
            row.Erase(ScimFdoTransferReasons.Expired);
            changed.Add(row);
        }
    }

    /// <summary>Ends transfers whose message was reconciled, superseded or cancelled outside this
    /// receiver.</summary>
    private async Task EndSettledAsync(
        HashSet<ScimFdoTransferRecord> changed,
        long now,
        CancellationToken cancellationToken
    )
    {
        var settled = await Transfers
            .Where(row => row.EndedTicks == null
                && !OpenMessages.Any(message => message.OperationId == row.OperationId))
            .OrderBy(row => row.ExpiresTicks)
            .Take(CleanupBatch)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (settled.Count == 0)
        {
            return;
        }

        var operations = settled
            .Select(row => row.OperationId)
            .ToList();

        var outcomes = await _writer
            .Context
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .Where(message => message.Pipeline == _pipeline && operations.Contains(message.OperationId))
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

            changed.Add(row);
        }
    }

    private async Task RemoveObsoleteAsync(
        ScimCreateSession session,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var cutoff = now.UtcTicks - Math.Min(now.UtcTicks, _route.CompletedRetention.Ticks);

        // WHY: Retain cross-operation evidence while an outbox message can still need it after crash recovery.
        var obsolete = await Transfers
            .Where(row => row.EndedTicks <= cutoff
                && !OpenMessages.Any(message => message.OperationId == row.OperationId))
            .OrderBy(row => row.EndedTicks)
            .Take(CleanupBatch)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in obsolete)
        {
            session.Approve(_writer.Context.Remove(row));
        }
    }
}
