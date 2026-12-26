namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    /// <summary>Requests a correlated, scoped repair or safe cancellation. Repetition never resets attempt
    /// counters.</summary>
    public Task<bool> RequestRecoveryAsync(
        ScimProvisioningScope administrator,
        string messageId,
        ScimRepairMethod method,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(messageId);
        if (!SameInventory(administrator)
            || _recovery is null
            || !Enum.IsDefined(method))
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

                var row = await Message(messageId)
                    .SingleOrDefaultAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                if (row is null
                    || !_recovery.CanManage(administrator, row.Operation())
                    || row.State is not (ScimDeliveryState.Blocked or ScimDeliveryState.Unknown))
                {
                    return false;
                }

                var repair = await DetectBlockAsync(
                        session,
                        row,
                        _clock.GetUtcNow()
                            .UtcTicks,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                if (repair.Claim is not null
                    || (repair.Attempts != 0 && repair.Method != method)
                    || repair.Finished.HasValue)
                {
                    return false;
                }

                repair.RequestedBy ??= administrator.ActorId;
                repair.RequestedAt ??= _clock.GetUtcNow()
                    .UtcTicks;

                repair.RequestedPolicy = _options.PolicyRevision;
                repair.ManualGrant = true;
                repair.Method = method;
                repair.Pending = repair.Attempts < _options.Attempts;
                Change(session, repair);

                return repair.Pending;
            },
            cancellationToken);
    }

    private async Task<ScimRecoveryRecord> DetectBlockAsync(
        ScimCreateSession session,
        ScimDeliveryMessage row,
        long now,
        CancellationToken cancellationToken
    )
    {
        var stream = await Context
            .Set<ScimDeliveryStreamRecord>()
            .AsTracking()
            .SingleAsync(item => item.Id == row.Stream, cancellationToken)
            .ConfigureAwait(false);

        var all = Context.Set<ScimDeliveryMessage>();
        var sensitive = row.Impact != ScimTargetImpact.Ordinary
            ? row
            : await all
                .Where(item => item.Stream == row.Stream
                    && item.Sequence >= row.Sequence
                    && item.Impact != ScimTargetImpact.Ordinary)
                .OrderBy(item => item.Sequence)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

        var record = stream.RecoveryId is null
            ? null
            : await Context
                .Set<ScimRecoveryRecord>()
                .AsTracking()
                .SingleAsync(item => item.Id == stream.RecoveryId, cancellationToken)
                .ConfigureAwait(false);

        if (record is null)
        {
            record = new ScimRecoveryRecord(
                id: Guid
                    .NewGuid()
                    .ToString("N"),
                first: row.Id,
                last: row.Id,
                stream: stream.Id,
                pipeline: row.Pipeline,
                impactMessage: row.Id,
                policyRevision: _options.PolicyRevision)
            {
                LastObstacle = _recovery switch
                {
                    null => "missing-recovery-adapter",
                    _ when !_options.AutomaticRecovery => "manual-authorization",
                    _ => row.OutcomeReason,
                },
                FirstDetected = now,
                Method = row.ManagementMarker is not null
                    ? ScimRepairMethod.Redeliver
                    : _options.AutomaticRepairMethod,
                Due = now,
                Pending = row.OutcomeReason == "maximum-age" && _options.AutomaticRecovery,
            };

            Context.Add(record);
            stream.RecoveryId = record.Id;
            session.Approve(Context.Entry(stream));
        }

        if (sensitive is not null
            && record.IncidentId is null)
        {
            record.Impact = sensitive.Impact;
            record.ImpactMessage = sensitive.Id;
            record.IncidentId = Guid
                .NewGuid()
                .ToString("N");

            record.FirstDetected = now;
            record.Pending |= _options.AutomaticRecovery;
            record.NextEscalation = Add(now, _options.Escalation);
            Notice(session, record, sensitive, ScimIncidentStage.Opened, Add(now, _options.InitialNoticeDelay), now);
        }

        Change(session, record);

        return record;
    }

    private void Change(
        ScimCreateSession session,
        ScimRecoveryRecord repair
    )
    {
        repair.Version++;
        session.Approve(Context.Entry(repair));
    }

    private sealed record RepairClaim(
        ScimRepairRequest Request,
        string Token
    );

    private sealed record AffectedEffect(
        ScimDeliveryMessage Job,
        ScimRecoveryRecord Repair
    );
}
