namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    private async Task MaintainRecoveryAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var now = _clock.GetUtcNow()
            .UtcTicks;

        await RetireWithdrawnAsync(scope, now, cancellationToken)
            .ConfigureAwait(false);

        var current = await RunTargetMutationAsync(
                scope,
                (session, unitCancellationToken) => MaintainRecoveryRecordsAsync(session, now, unitCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        if (!current)
        {
            return;
        }

        await SendNoticeAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        if (_recovery is not null)
        {
            await RunRepairAsync(scope, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<bool> MaintainRecoveryRecordsAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        if (!await EnsureCurrentPolicyAsync(session, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        await RefreshRecoveryPolicyAsync(session, now, cancellationToken)
            .ConfigureAwait(false);

        await DetectBlocksAsync(session, now, cancellationToken)
            .ConfigureAwait(false);

        await EscalateDueAsync(session, now, cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <summary>Moves a batch of outdated open recoveries to the current policy and, under automatic recovery, marks
    /// the oldest blocking prerequisite pending.</summary>
    private async Task RefreshRecoveryPolicyAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var outdated = await Context
            .Set<ScimRecoveryRecord>()
            .AsTracking()
            .Where(record => record.Pipeline == _pipeline
                && record.Finished == null
                && record.PolicyRevision != _options.PolicyRevision)
            .OrderBy(record => record.FirstDetected)
            .Take(32)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        RefreshPolicy(session, outdated, now);
        if (_options.AutomaticRecovery)
        {
            var prerequisite = await BlockedPrerequisites()
                .OrderBy(record => record.FirstDetected)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (prerequisite is not null)
            {
                prerequisite.Pending = true;
                Change(session, prerequisite);
            }
        }
    }

    /// <summary>Blocks one indirectly blocked or aged effect and records the blocks and additional impacts not yet
    /// reported.</summary>
    private async Task DetectBlocksAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var expiredBefore = _options.MaximumAge is { } age
            ? now - Math.Min(now, age.Ticks)
            : -1;

        var indirect = await IndirectlyBlocked(expiredBefore)
            .OrderBy(row => row.Sequence)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (indirect is not null)
        {
            // WHY: An attempt without a known outcome may have reached the target. Only the unknown state lets the host
            // verify that.
            indirect.State = indirect.Uncertain
                ? ScimDeliveryState.Unknown
                : ScimDeliveryState.Blocked;

            indirect.OutcomeReason = indirect.Created <= expiredBefore
                ? "maximum-age"
                : "prerequisite-blocked";

            Approve(session, indirect);
            await DetectBlockAsync(session, indirect, now, cancellationToken)
                .ConfigureAwait(false);
        }

        var related = await UnreportedBlocks()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (related is not null)
        {
            await DetectBlockAsync(session, related, now, cancellationToken)
                .ConfigureAwait(false);
        }

        if (_options.NotifyEachAffectedEffect)
        {
            var additional = await AdditionalImpacts()
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (additional is not null)
            {
                Notice(session, additional.Repair, additional.Job, ScimIncidentStage.AdditionalImpact, now, now);
                Change(session, additional.Repair);
            }
        }
    }

    private async Task EscalateDueAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var due = await Context
            .Set<ScimRecoveryRecord>()
            .AsTracking()
            .Where(record => record.Pipeline == _pipeline && record.Finished == null && record.NextEscalation <= now)
            .OrderBy(record => record.NextEscalation)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (due is not null)
        {
            var impacted = await Context
                .Set<ScimDeliveryMessage>()
                .AsTracking()
                .SingleAsync(row => row.Id == due.ImpactMessage, cancellationToken)
                .ConfigureAwait(false);

            Escalate(session, due, impacted, now);
        }
    }

    /// <summary>Moves open recoveries to the current policy revision and reschedules their escalation.</summary>
    private void RefreshPolicy(
        ScimCreateSession session,
        List<ScimRecoveryRecord> outdated,
        long now
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < outdated.Count; index++)
        {
            var record = outdated[index];
            record.PolicyRevision = _options.PolicyRevision;
            if (record.IncidentId is not null)
            {
                var anchor = Add(record.FirstDetected, _options.Escalation);
                record.NextEscalation = record.Escalated && now >= anchor
                    ? Add(now - (now - anchor) % _options.Reminder.Ticks, _options.Reminder)
                    : anchor;

                if (!record.ManualGrant
                    && _options.AutomaticRecovery
                    && record.Attempts < _options.Attempts)
                {
                    record.Pending = true;
                }
            }

            Change(session, record);
        }
    }

    /// <summary>Open, untried recoveries whose stream blocks a pending or blocked sensitive dependent effect.</summary>
    private IQueryable<ScimRecoveryRecord> BlockedPrerequisites()
    {
        var all = Context.Set<ScimDeliveryMessage>();
        var dependencies = Context.Set<ScimDeliveryDependency>();

        return Context
            .Set<ScimRecoveryRecord>()
            .AsTracking()
            .Where(record => record.Pipeline == _pipeline
                && record.Finished == null
                && !record.Pending
                && record.Attempts == 0
                && dependencies.Any(link => link.Requires == record.Stream
                    && all.Any(job => job.Id == link.Message
                        && job.Impact != ScimTargetImpact.Ordinary
                        && (job.State == ScimDeliveryState.Pending
                            || job.State == ScimDeliveryState.Blocked
                            || job.State == ScimDeliveryState.Unknown))
                    && !Context
                        .Set<ScimDeliveryStreamRecord>()
                        .Any(stream => stream.Id == link.Requires
                            && stream.ConfirmedRevision >= link.MinimumRevision
                            && (!link.RequireLive || !stream.Tombstoned))));
    }

    /// <summary>Pending effects that exceeded the maximum age or depend on a stream under open recovery.</summary>
    private IQueryable<ScimDeliveryMessage> IndirectlyBlocked(
        long expiredBefore
    )
    {
        var dependencies = Context.Set<ScimDeliveryDependency>();
        var recoveries = Context.Set<ScimRecoveryRecord>();

        return Context
            .Set<ScimDeliveryMessage>()
            .AsTracking()
            .Where(row => row.Pipeline == _pipeline
                && row.State == ScimDeliveryState.Pending
                && (row.Created <= expiredBefore
                    || (row.Impact != ScimTargetImpact.Ordinary
                        && dependencies.Any(link => link.Message == row.Id
                            && recoveries.Any(repair => repair.Stream == link.Requires && repair.Finished == null)))));
    }

    /// <summary>Blocked or unknown effects whose recovery has no incident although a later sensitive effect
    /// waits.</summary>
    private IQueryable<ScimDeliveryMessage> UnreportedBlocks()
    {
        var all = Context
            .Set<ScimDeliveryMessage>()
            .AsTracking();

        return from row in all
            join stream in Context.Set<ScimDeliveryStreamRecord>() on row.Stream equals stream.Id
            join repair in Context.Set<ScimRecoveryRecord>() on stream.RecoveryId equals repair.Id
            where row.Pipeline == _pipeline
                && (row.State == ScimDeliveryState.Blocked || row.State == ScimDeliveryState.Unknown)
                && repair.IncidentId == null
                && all.Any(later => later.Stream == row.Stream
                    && later.Sequence > row.Sequence
                    && later.Impact != ScimTargetImpact.Ordinary)
            select row;
    }

    /// <summary>The next sensitive effect behind an open incident that its notices have not yet reported.</summary>
    private IQueryable<AffectedEffect> AdditionalImpacts() => from job in Context
            .Set<ScimDeliveryMessage>()
            .AsTracking()
        join repair in Context
            .Set<ScimRecoveryRecord>()
            .AsTracking() on job.Stream equals repair.Stream
        where job.Pipeline == _pipeline
            && repair.IncidentId != null
            && repair.Finished == null
            && job.Impact != ScimTargetImpact.Ordinary
            && job.Sequence > repair.LastNotifiedSequence
        orderby job.Sequence
        select new AffectedEffect(job, repair);

    private void Escalate(
        ScimCreateSession session,
        ScimRecoveryRecord due,
        ScimDeliveryMessage impacted,
        long now
    )
    {
        var first = Add(due.FirstDetected, _options.Escalation);
        var stage = due.Escalated
            ? ScimIncidentStage.Reminder
            : ScimIncidentStage.Escalated;

        var scheduled = due.Escalated
            ? due.NextEscalation
            ?? throw new InvalidOperationException("An escalated incident schedules its next reminder.")
            : first;

        if (now >= scheduled)
        {
            Notice(session, due, impacted, stage, scheduled, now);
            due.Escalated = true;
        }

        due.NextEscalation = now < first
            ? first
            : Add(now - (now - first) % _options.Reminder.Ticks, _options.Reminder);

        due.PolicyRevision = _options.PolicyRevision;
        Change(session, due);
    }
}
