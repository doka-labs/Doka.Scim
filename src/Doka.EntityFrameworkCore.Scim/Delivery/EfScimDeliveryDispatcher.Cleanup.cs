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
                    now => DueMessages(RetentionCutoffs.At(_options, now)),
                    CleanMessagesAsync,
                    token),
                cancellationToken)
            .ConfigureAwait(false);

        await RunCleanupAsync(
                "recoveries",
                token => RunPolicyCleanupAsync(scope, DueRecoveries, CleanRecoveryAsync, token),
                cancellationToken)
            .ConfigureAwait(false);

        if (_receiverCleanup is not null)
        {
            await RunCleanupAsync("receiver", _receiverCleanup, cancellationToken)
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

    /// <summary>Completed messages whose released values or remaining record outlived their retention.</summary>
    private IQueryable<ScimDeliveryMessage> DueMessages(
        RetentionCutoffs due
    ) => Context
        .Set<ScimDeliveryMessage>()
        .Where(row => row.Pipeline == _pipeline
            && ((row.State == ScimDeliveryState.Confirmed
                    && ((row.Payload != null && row.Finished <= due.Payload)
                        || (row.Payload == null && row.Finished <= due.History)))
                || ((row.State == ScimDeliveryState.Superseded || row.State == ScimDeliveryState.Cancelled)
                    && ((row.Payload != null && row.Finished <= due.RetiredPayload)
                        || (row.Payload == null
                            && row.Finished <= due.RetiredHistory
                            && !Context
                                .Set<ScimRecoveryRecord>()
                                .Any(repair => repair.Id == row.RecoveryId
                                    && repair.IncidentId != null
                                    && repair.Cleared == null))))));

    private async Task CleanMessagesAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var due = RetentionCutoffs.At(_options, now);
        var eligible = await DueMessages(due)
            .AsTracking()
            .OrderBy(row => row.Finished)
            .Take(64)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var item in eligible)
        {
            var retired = item.State != ScimDeliveryState.Confirmed;
            if (item.Finished
                <= (retired
                    ? due.RetiredPayload
                    : due.Payload))
            {
                item.Payload = null;
            }

            var clearancePending = retired
                && await Context
                    .Set<ScimRecoveryRecord>()
                    .AnyAsync(
                        repair => repair.Id == item.RecoveryId && repair.IncidentId != null && repair.Cleared == null,
                        cancellationToken)
                    .ConfigureAwait(false);

            if (!clearancePending
                && item.Finished
                <= (retired
                    ? due.RetiredHistory
                    : due.History)
                && item.Payload is null)
            {
                var links = await Context
                    .Set<ScimDeliveryDependency>()
                    .AsTracking()
                    .Where(link => link.Message == item.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (var link in links)
                {
                    session.Approve(Context.Remove(link));
                }

                var transitions = await Context
                    .Set<ScimDeliveryTransitionRecord>()
                    .AsTracking()
                    .Where(transition => transition.Message == item.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (var transition in transitions)
                {
                    session.Approve(Context.Remove(transition));
                }

                session.Approve(Context.Remove(item));
            }
            else
            {
                Approve(session, item);
            }
        }
    }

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
                && !Context
                    .Set<ScimNoticeRecord>()
                    .Any(note => note.Recovery == record.Id && note.Accepted == null)
                && !Context
                    .Set<ScimDeliveryMessage>()
                    .Any(row => row.RecoveryId == record.Id && row.Payload != null));
    }

    private async Task CleanRecoveryAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var records = await DueRecoveries(now)
            .AsTracking()
            .Take(32)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < records.Count; index++)
        {
            var record = records[index];
            var notices = await Context
                .Set<ScimNoticeRecord>()
                .AsTracking()
                .Where(note => note.Recovery == record.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
            // arrays or spans.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var position = 0; position < notices.Count; position++)
            {
                session.Approve(Context.Remove(notices[position]));
            }

            session.Approve(Context.Remove(record));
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
    }
}
