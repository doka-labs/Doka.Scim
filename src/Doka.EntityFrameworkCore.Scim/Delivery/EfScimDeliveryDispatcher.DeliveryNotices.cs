namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    /// <summary>Returns authorized, value-free operational notices from the durable host inbox, each with the state of
    /// its own delivery.</summary>
    public async Task<IReadOnlyList<ScimNoticeDelivery>> ReadNoticesAsync(
        ScimProvisioningScope administrator,
        string incidentId,
        IScimTargetAdministration authority,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(incidentId);
        ArgumentNullException.ThrowIfNull(authority);
        if (!SameInventory(administrator))
        {
            return [];
        }

        var rows = await Context
            .Set<ScimNoticeRecord>()
            .AsNoTracking()
            .Where(row => row.Pipeline == _pipeline && row.Incident == incidentId)
            .OrderBy(row => row.Number)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(row => new ScimNoticeDelivery(
                PublicNotice(row),
                row.Attempts,
                Time(row.Accepted),
                row.Accepted.HasValue
                    ? null
                    : Time(row.Due)))
            .Where(delivery => authority.CanInspect(administrator, delivery.Notice.Affected))
            .ToArray();
    }

    /// <summary>Acknowledges receipt of an operator notice without confirming the target effect or silencing
    /// escalation.</summary>
    public Task<bool> AcknowledgeNoticeAsync(
        ScimProvisioningScope administrator,
        string noticeId,
        IScimTargetAdministration authority,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(noticeId);
        ArgumentNullException.ThrowIfNull(authority);
        if (!SameInventory(administrator))
        {
            return Task.FromResult(false);
        }

        return RunTargetMutationAsync(
            administrator,
            async (session, unitCancellationToken) =>
            {
                var row = await Context
                    .Set<ScimNoticeRecord>()
                    .AsTracking()
                    .SingleOrDefaultAsync(
                        item => item.Pipeline == _pipeline && item.Id == noticeId,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                if (row is null
                    || !authority.CanInspect(
                        administrator,
                        PublicNotice(row)
                            .Affected))
                {
                    return false;
                }

                if (!row.Accepted.HasValue)
                {
                    row.Accepted = _clock.GetUtcNow()
                        .UtcTicks;

                    row.Claim = null;
                    row.Version++;
                    session.Approve(Context.Entry(row));
                }

                return true;
            },
            cancellationToken);
    }

    /// <summary>Approves a manually gated clearance only after technical recovery is durably established.</summary>
    public Task<bool> ApproveClearanceAsync(
        ScimProvisioningScope administrator,
        string incidentId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(incidentId);
        if (_recovery is null
            || !SameInventory(administrator))
        {
            return Task.FromResult(false);
        }

        return RunTargetMutationAsync(
            administrator,
            async (session, unitCancellationToken) =>
            {
                if (!await EnsureCurrentPolicyAsync(session, unitCancellationToken)
                    .ConfigureAwait(false))
                {
                    return false;
                }

                var record = await Context
                    .Set<ScimRecoveryRecord>()
                    .AsTracking()
                    .SingleOrDefaultAsync(
                        row => row.Pipeline == _pipeline && row.IncidentId == incidentId,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                if (record?.Finished is null
                    || record.Evidence is null
                    || record.Cleared.HasValue)
                {
                    return false;
                }

                var message = await Message(record.ImpactMessage)
                    .SingleAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                if (!_recovery.CanManage(administrator, message.Operation()))
                {
                    return false;
                }

                var now = _clock.GetUtcNow()
                    .UtcTicks;

                record.Cleared = now;
                Notice(session, record, message, ScimIncidentStage.Cleared, now, now);
                Change(session, record);

                return true;
            },
            cancellationToken);
    }

    private void Notice(
        ScimCreateSession session,
        ScimRecoveryRecord record,
        ScimDeliveryMessage message,
        ScimIncidentStage stage,
        long due,
        long now
    )
    {
        record.LastNotifiedSequence = Math.Max(record.LastNotifiedSequence, message.Sequence);
        var notice = new ScimNoticeRecord(
            id: Guid
                .NewGuid()
                .ToString("N"),
            recovery: record.Id,
            pipeline: record.Pipeline,
            incident: record.IncidentId
            ?? throw new InvalidOperationException("A recovery notice belongs to an open incident."),
            @event: JsonSerializer.Serialize(message.Operation()),
            reason: stage == ScimIncidentStage.Cleared
                ? "recovery-proved"
                : record.LastObstacle ?? message.OutcomeReason ?? "target-unconfirmed",
            policy: _options.PolicyRevision)
        {
            Number = ++record.NoticeRevision,
            Impact = record.Impact,
            Stage = stage,
            FirstDetected = record.FirstDetected,
            Scheduled = due,
            Issued = now,
            Due = due,
        };

        session.Approve(Context.Add(notice));
    }

    private async Task SendNoticeAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        if (_notices is null)
        {
            return;
        }

        var notice = await RunTargetMutationAsync(scope, ClaimNoticeAsync, cancellationToken)
            .ConfigureAwait(false);

        if (notice is null)
        {
            return;
        }

        bool accepted;
        try
        {
            accepted = await _notices
                .NotifyAsync(notice.Message, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsHostFailure(ex, cancellationToken))
        {
            accepted = false;
        }

        if (!accepted)
        {
            ScimDeliveryLog.NoticeRefused(Context, notice.Message);
        }

        await RunTargetMutationAsync(
                scope,
                (session, unitCancellationToken) => RecordNoticeAsync(session, notice, accepted, unitCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<NoticeClaim?> ClaimNoticeAsync(
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        if (!await EnsureCurrentPolicyAsync(session, cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        var now = _clock.GetUtcNow()
            .UtcTicks;

        var rows = Context
            .Set<ScimNoticeRecord>()
            .AsTracking();

        // WHY: An incident belongs to one recovery. Naming both lets the search for an earlier notice use the index of
        // the recovery instead of reading the whole history of notices.
        var row = await rows
            .Where(item => item.Pipeline == _pipeline
                && item.Accepted == null
                && item.Due <= now
                && !rows.Any(prior
                    => prior.Recovery == item.Recovery
                    && prior.Incident == item.Incident
                    && prior.Number < item.Number
                    && prior.Accepted == null))
            .OrderBy(item => item.Due)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        row.Claim = Guid
            .NewGuid()
            .ToString("N");

        row.Attempts++;
        row.Version++;
        row.Due = Add(now, _options.Lease);
        session.Approve(Context.Entry(row));

        return new NoticeClaim(row.Claim, PublicNotice(row));
    }

    private async Task<bool> RecordNoticeAsync(
        ScimCreateSession session,
        NoticeClaim notice,
        bool accepted,
        CancellationToken cancellationToken
    )
    {
        if (!await EnsureCurrentPolicyAsync(session, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        var row = await Context
            .Set<ScimNoticeRecord>()
            .AsTracking()
            .SingleAsync(item => item.Id == notice.Message.NoticeId, cancellationToken)
            .ConfigureAwait(false);

        if (row.Claim != notice.Token
            || row.Accepted.HasValue)
        {
            return false;
        }

        var now = _clock.GetUtcNow()
            .UtcTicks;

        row.Claim = null;
        row.Version++;
        if (accepted)
        {
            row.Accepted = now;
        }
        else
        {
            row.Due = Add(now, NextDelay(row.Attempts, null));
        }

        session.Approve(Context.Entry(row));

        return true;
    }

    private static ScimIncidentNotice PublicNotice(
        ScimNoticeRecord row
    ) => new(
        row.Id,
        row.Incident,
        row.Number,
        row.Stage,
        row.Impact,
        ScimJsonValues.Required<ScimTargetOperation>(row.Event),
        new DateTimeOffset(row.FirstDetected, TimeSpan.Zero),
        new DateTimeOffset(row.Scheduled, TimeSpan.Zero),
        new DateTimeOffset(row.Issued, TimeSpan.Zero),
        row.Policy,
        row.Reason);

    private sealed record NoticeClaim(
        string Token,
        ScimIncidentNotice Message
    );
}
