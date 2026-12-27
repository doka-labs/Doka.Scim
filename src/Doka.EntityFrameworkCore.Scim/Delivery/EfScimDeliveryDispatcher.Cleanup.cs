namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    /// <summary>Removes what the retention of this pipeline no longer covers. A failure is logged and leaves the due
    /// rows for the next pass.</summary>
    private async Task CleanUpAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        await RunCleanupAsync(
                "messages",
                token => RunPolicyCleanupAsync(
                    scope,
                    now => DueMessages(RetentionCutoffs.At(_options, now), 1),
                    CleanMessagesAsync,
                    token),
                cancellationToken)
            .ConfigureAwait(false);

        await RunCleanupAsync(
                "recoveries",
                token => RunPolicyCleanupAsync(
                    scope,
                    now => DueRecoveries(now)
                        .OrderBy(row => row.Finished)
                        .Take(1),
                    CleanRecoveryAsync,
                    token),
                cancellationToken)
            .ConfigureAwait(false);

        if (_receiverCleanup is { } receiver)
        {
            await RunCleanupAsync(
                    "receiver",
                    token => RunPolicyCleanupAsync(scope, receiver.Due, receiver.CleanAsync, token),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task RunCleanupAsync(
        string part,
        Func<CancellationToken, Task> cleanup,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await cleanup(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException ex) when (IsClaimLoss(ex))
        {
            // WHY: Another worker changed one of the rows; the rows still due stay in the cleanup backlog.
        }
        catch (Exception ex) when (IsHostFailure(ex, cancellationToken))
        {
            ScimDeliveryLog.CleanupFailed(
                Context,
                _profile,
                part,
                ex.GetType()
                    .Name);
        }
    }

    private async Task RunPolicyCleanupAsync<TRow>(
        ScimProvisioningScope scope,
        Func<long, IQueryable<TRow>> due,
        Func<ScimCreateSession, long, CancellationToken, Task> clean,
        CancellationToken cancellationToken
    )
        where TRow : class
    {
        // WHY: Most passes have nothing to remove, and this read spares them the lock of the target inventory. The
        // unit below reads the due rows again under that lock.
        if (!await due(
                _clock.GetUtcNow()
                    .UtcTicks)
            .AsNoTracking()
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        await RunTargetMutationAsync(
                scope,
                async (session, unitCancellationToken) =>
                {
                    if (!await EnsureCurrentPolicyAsync(session, unitCancellationToken)
                        .ConfigureAwait(false))
                    {
                        return false;
                    }

                    await clean(
                            session,
                            _clock.GetUtcNow()
                                .UtcTicks,
                            unitCancellationToken)
                        .ConfigureAwait(false);

                    return true;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Each part reads one range of the (Pipeline, State, PayloadState, Finished) index in its order and stops
    // after the requested rows. With one condition over all parts, the engines sort every due row or scan the table.
    /// <summary>Completed messages whose released values or remaining record outlived their retention.</summary>
    /// <param name="due">The latest completion times that are due.</param>
    /// <param name="count">The number of messages the caller reads, oldest first; null for all of them.</param>
    private IQueryable<ScimDeliveryMessage> DueMessages(
        RetentionCutoffs due,
        int? count = null
    )
    {
        return Part(ScimDeliveryState.Confirmed, ScimDeliveryPayloadState.Stored, due.Payload)
            .Concat(Part(ScimDeliveryState.Confirmed, ScimDeliveryPayloadState.Removed, due.History))
            .Concat(Part(ScimDeliveryState.Superseded, ScimDeliveryPayloadState.Stored, due.RetiredPayload))
            .Concat(Part(ScimDeliveryState.Superseded, ScimDeliveryPayloadState.Removed, due.RetiredHistory))
            .Concat(Part(ScimDeliveryState.Cancelled, ScimDeliveryPayloadState.Stored, due.RetiredPayload))
            .Concat(Part(ScimDeliveryState.Cancelled, ScimDeliveryPayloadState.Removed, due.RetiredHistory));

        IQueryable<ScimDeliveryMessage> Part(
            ScimDeliveryState state,
            ScimDeliveryPayloadState payload,
            long cutoff
        )
        {
            var rows = Context
                .Set<ScimDeliveryMessage>()
                .Where(row => row.Pipeline == _pipeline
                    && row.State == state
                    && row.PayloadState == payload
                    && row.Finished <= cutoff);

            if (state != ScimDeliveryState.Confirmed
                && payload == ScimDeliveryPayloadState.Removed)
            {
                rows = rows.Where(row => !Context
                    .Set<ScimRecoveryRecord>()
                    .Any(repair => repair.Id == row.RecoveryId && repair.IncidentId != null && repair.Cleared == null));
            }

            return count is { } limit
                ? rows
                    .OrderBy(row => row.Finished)
                    .Take(limit)
                : rows;
        }
    }

    private async Task CleanMessagesAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var due = RetentionCutoffs.At(_options, now);
        var eligible = await DueMessages(due, 64)
            .AsTracking()
            .OrderBy(row => row.Finished)
            .Take(64)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var item in eligible)
        {
            if (item.Finished <= due.PayloadOf(item))
            {
                item.Payload = null;
            }
        }

        var outlived = eligible
            .Where(item => item.Payload is null && item.Finished <= due.HistoryOf(item))
            .ToArray();

        var open = await ReadOpenRepairsAsync(outlived, cancellationToken)
            .ConfigureAwait(false);

        var removed = outlived
            .Where(item => item.State == ScimDeliveryState.Confirmed
                || item.RecoveryId is not { } recovery
                || !open.Contains(recovery))
            .ToArray();

        foreach (var item in eligible.Except(removed))
        {
            Approve(session, item);
        }

        await RemoveMessagesAsync(session, removed, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads which recoveries of the retired messages still have an open incident.</summary>
    private async Task<HashSet<string>> ReadOpenRepairsAsync(
        ScimDeliveryMessage[] messages,
        CancellationToken cancellationToken
    )
    {
        var recoveries = messages
            .Where(item => item.State != ScimDeliveryState.Confirmed)
            .Select(item => item.RecoveryId)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return recoveries.Length == 0
            ? []
            : await Context
                .Set<ScimRecoveryRecord>()
                .Where(repair => recoveries.Contains(repair.Id) && repair.IncidentId != null && repair.Cleared == null)
                .Select(repair => repair.Id)
                .ToHashSetAsync(StringComparer.Ordinal, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Removes the messages of one block with their dependencies and transitions.</summary>
    private async Task RemoveMessagesAsync(
        ScimCreateSession session,
        ScimDeliveryMessage[] messages,
        CancellationToken cancellationToken
    )
    {
        if (messages.Length == 0)
        {
            return;
        }

        var ids = messages
            .Select(item => item.Id)
            .ToArray();

        var links = await Context
            .Set<ScimDeliveryDependency>()
            .AsTracking()
            .Where(link => ids.Contains(link.Message))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        var transitions = await Context
            .Set<ScimDeliveryTransitionRecord>()
            .AsTracking()
            .Where(transition => ids.Contains(transition.Message))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in links
            .Concat<object>(transitions)
            .Concat(messages))
        {
            session.Approve(Context.Remove(row));
        }
    }

    // WHY: The counts look up the rows of one recovery at a time. For NOT EXISTS, MariaDB first collects all messages
    // with stored values from the whole table, and that while the target lock is held.
    /// <summary>Finished recoveries past their retention whose notices are accepted and whose messages keep no
    /// values.</summary>
    private IQueryable<ScimRecoveryRecord> DueRecoveries(
        long now
    )
    {
        var cutoff = now - Math.Min(now, _options.RetiredHistoryRetention.Ticks);

        return Context
            .Set<ScimRecoveryRecord>()
            .Where(record => record.Pipeline == _pipeline
                && record.Finished <= cutoff
                && (record.IncidentId == null || record.Cleared != null)
                && Context
                    .Set<ScimNoticeRecord>()
                    .Count(note => note.Recovery == record.Id && note.Accepted == null)
                < 1
                && Context
                    .Set<ScimDeliveryMessage>()
                    .Count(row => row.RecoveryId == record.Id && row.PayloadState == ScimDeliveryPayloadState.Stored)
                < 1);
    }

    private async Task CleanRecoveryAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var records = await DueRecoveries(now)
            .AsTracking()
            .OrderBy(record => record.Finished)
            .Take(32)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        if (records.Length == 0)
        {
            return;
        }

        var ids = records
            .Select(record => record.Id)
            .ToArray();

        var notices = await Context
            .Set<ScimNoticeRecord>()
            .AsTracking()
            .Where(note => ids.Contains(note.Recovery))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in notices.Concat<object>(records))
        {
            session.Approve(Context.Remove(row));
        }
    }

    /// <summary>Latest completion times whose values and records are due for removal.</summary>
    private sealed record RetentionCutoffs(
        long Payload,
        long History,
        long RetiredPayload,
        long RetiredHistory
    )
    {
        internal static RetentionCutoffs At(
            ScimDeliveryOptions options,
            long now
        ) => new(
            now - Math.Min(now, options.PayloadRetention.Ticks),
            now - Math.Min(now, options.HistoryRetention.Ticks),
            now - Math.Min(now, options.RetiredPayloadRetention.Ticks),
            now - Math.Min(now, options.RetiredHistoryRetention.Ticks));

        /// <summary>Gets the latest completion whose values are due, for the kind of this completed message.</summary>
        internal long PayloadOf(
            ScimDeliveryMessage message
        ) => message.State == ScimDeliveryState.Confirmed
            ? Payload
            : RetiredPayload;

        /// <summary>Gets the latest completion whose record is due, for the kind of this completed message.</summary>
        internal long HistoryOf(
            ScimDeliveryMessage message
        ) => message.State == ScimDeliveryState.Confirmed
            ? History
            : RetiredHistory;
    }
}
