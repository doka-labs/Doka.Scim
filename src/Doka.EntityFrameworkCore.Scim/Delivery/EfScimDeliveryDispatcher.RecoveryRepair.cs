namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    private async Task RunRepairAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var claim = await RunTargetMutationAsync(scope, ClaimRepairAsync, cancellationToken)
            .ConfigureAwait(false);

        if (claim is null)
        {
            return;
        }

        ScimRepairProof? proof;
        string obstacle;
        try
        {
            (proof, obstacle) = await AttemptRepairAsync(claim.Request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsHostFailure(ex, cancellationToken))
        {
            obstacle = "repair-outcome-unconfirmed";
            proof = null;
        }

        await RunTargetMutationAsync(
                scope,
                (session, unitCancellationToken) => CompleteRepairAsync(
                    session,
                    claim,
                    proof,
                    obstacle,
                    unitCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        await SendNoticeAsync(scope, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Verifies the claimed range and asks the recovery host to repair it; returns the proof, if any, and
    /// the obstacle recorded when no proof results.</summary>
    private async Task<(ScimRepairProof? Proof, string Obstacle)> AttemptRepairAsync(
        ScimRepairRequest request,
        CancellationToken cancellationToken
    )
    {
        var stream = await Message(request.First.MessageId)
            .AsNoTracking()
            .Select(row => row.Stream)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        var rows = await Context
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .Where(row => row.Stream == stream
                && row.Sequence >= request.First.Sequence
                && row.Sequence <= request.Last.Sequence)
            .OrderBy(row => row.Sequence)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (rows.Count == 0)
        {
            return (null, "repair-not-authorized");
        }

        if (rows.Any(row => row.CollectionKey != _profile.CollectionKey))
        {
            return (null, "collection-evidence-unavailable");
        }

        if (!await Recovery
            .IsAuthorizedAsync(request, cancellationToken)
            .ConfigureAwait(false))
        {
            return (null, "repair-not-authorized");
        }

        var inputs = new List<ScimRepairItem>(rows.Count);
        var obstacle = await CollectRepairInputsAsync(request, rows, inputs, cancellationToken)
            .ConfigureAwait(false);

        if (inputs.Count != rows.Count)
        {
            return (null, obstacle);
        }

        var proof = await Recovery
            .RepairAsync(request, inputs, cancellationToken)
            .ConfigureAwait(false);

        return (proof, obstacle);
    }

    /// <summary>Adds the repair input of each row in order and stops at the first row that cannot be repaired by the
    /// requested method; returns the obstacle recorded when the repair yields no proof.</summary>
    private async Task<string> CollectRepairInputsAsync(
        ScimRepairRequest request,
        List<ScimDeliveryMessage> rows,
        List<ScimRepairItem> inputs,
        CancellationToken cancellationToken
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            if (request.Requested != ScimRepairMethod.Redeliver)
            {
                if (row.ManagementMarker is not null)
                {
                    return "exact-management-effect-required";
                }

                inputs.Add(new ScimRepairItem(row.Operation(), default));
                continue;
            }

            if (row.Payload is null
                || row.Generation != _profile.Generation
                || !await _receiver
                    .IsAuthorizedAsync(
                        row.Operation(),
                        ScimJsonValues.Required<string[]>(row.Fields),
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                return "current-input-release-unavailable";
            }

            var payload = await WithoutEndedMaintenanceAsync(row.Payload, cancellationToken)
                .ConfigureAwait(false);

            using var document = JsonDocument.Parse(payload);
            inputs.Add(new ScimRepairItem(row.Operation(), document.RootElement.Clone()));
        }

        return "target-proof-missing";
    }

    private async Task<RepairClaim?> ClaimRepairAsync(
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

        var repair = await DueRepairs(now)
            .OrderBy(row => row.Due)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (repair is null)
        {
            return null;
        }

        if (repair.Attempts >= _options.Attempts
            || (repair.FirstAttempt.HasValue && now >= Add(repair.FirstAttempt.Value, _options.Budget)))
        {
            repair.Pending = false;
            repair.Claim = null;
            Change(session, repair);

            return null;
        }

        var first = await Message(repair.First)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        if (repair.ManualGrant
            && (repair.RequestedPolicy != _options.PolicyRevision
                || repair.RequestedBy is null
                || !Recovery.CanManage(
                    new ScimProvisioningScope(_profile.Tenant, _profile.Source, repair.RequestedBy),
                    first.Operation())))
        {
            repair.Pending = false;
            Change(session, repair);

            return null;
        }

        var last = await Context
            .Set<ScimDeliveryMessage>()
            .Where(row => row.Stream == repair.Stream)
            .OrderByDescending(row => row.Sequence)
            .FirstAsync(cancellationToken)
            .ConfigureAwait(false);

        repair.Last = last.Id;
        repair.FirstAttempt ??= now;
        repair.Attempts++;
        repair.Claim = Guid
            .NewGuid()
            .ToString("N");

        repair.Due = Add(now, _options.Lease);
        repair.PolicyRevision = _options.PolicyRevision;
        Change(session, repair);

        return new RepairClaim(
            new ScimRepairRequest(
                repair.Id,
                first.Operation(),
                last.Operation(),
                repair.PolicyRevision,
                _profile.Generation,
                repair.Method,
                repair.IncidentId),
            repair.Claim);
    }

    /// <summary>Pending, due and permitted recoveries whose stream has no effect still waiting on a
    /// prerequisite.</summary>
    private IQueryable<ScimRecoveryRecord> DueRepairs(
        long now
    ) => Context
        .Set<ScimRecoveryRecord>()
        .AsTracking()
        .Where(row => row.Pipeline == _pipeline
            && row.Pending
            && row.Finished == null
            && row.Due <= now
            && (_options.AutomaticRecovery || (row.ManualGrant && row.RequestedPolicy == _options.PolicyRevision))
            && !Context
                .Set<ScimDeliveryMessage>()
                .Any(job => job.Stream == row.Stream
                    && job.State != ScimDeliveryState.Confirmed
                    && job.State != ScimDeliveryState.Superseded
                    && job.State != ScimDeliveryState.Cancelled
                    && Context
                        .Set<ScimDeliveryDependency>()
                        .Any(link => link.Message == job.Id
                            && !Context
                                .Set<ScimDeliveryStreamRecord>()
                                .Any(prior => prior.Id == link.Requires
                                    && prior.ConfirmedRevision >= link.MinimumRevision
                                    && (!link.RequireLive || !prior.Tombstoned)))));

    private async Task<bool> CompleteRepairAsync(
        ScimCreateSession session,
        RepairClaim claim,
        ScimRepairProof? proof,
        string obstacle,
        CancellationToken cancellationToken
    )
    {
        if (!await EnsureCurrentPolicyAsync(session, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        var request = claim.Request;
        var record = await Context
            .Set<ScimRecoveryRecord>()
            .AsTracking()
            .SingleAsync(row => row.Id == request.RecoveryId, cancellationToken)
            .ConfigureAwait(false);

        if (record.Claim != claim.Token
            || record.Finished.HasValue)
        {
            return false;
        }

        var stream = await Context
            .Set<ScimDeliveryStreamRecord>()
            .AsTracking()
            .SingleAsync(row => row.Id == record.Stream, cancellationToken)
            .ConfigureAwait(false);

        var now = _clock.GetUtcNow()
            .UtcTicks;

        record.Claim = null;
        if (RejectsProof(proof, record, stream, request))
        {
            record.LastObstacle = proof is null
                ? obstacle
                : "target-proof-mismatch";

            record.Due = Add(now, NextDelay(record.Attempts, null));
            record.Pending = record.Attempts < _options.Attempts
                && record.Due
                < Add(
                    record.FirstAttempt
                    ?? throw new InvalidOperationException("A claimed repair records its first attempt."),
                    _options.Budget);

            Change(session, record);

            return false;
        }

        var jobs = await Context
            .Set<ScimDeliveryMessage>()
            .AsTracking()
            .Where(row => row.Stream == record.Stream
                && row.Sequence >= request.First.Sequence
                && row.Sequence <= request.Last.Sequence)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        FinishRepair(
            session,
            record,
            stream,
            jobs,
            proof,
            request,
            now);

        return true;
    }

    private bool RejectsProof(
        [NotNullWhen(false)] ScimRepairProof? proof,
        ScimRecoveryRecord record,
        ScimDeliveryStreamRecord stream,
        ScimRepairRequest request
    ) => proof is null
        || proof.RecoveryId != record.Id
        || proof.ThroughSequence != request.Last.Sequence
        || proof.Method != request.Requested
        || proof.PolicyRevision != _options.PolicyRevision
        || proof.TargetIncarnation == Guid.Empty
        || proof.EvidenceId == Guid.Empty
        || proof.AppliedResourceRevision < 0
        || proof.AppliedResourceRevision > request.Last.ResourceRevision
        || (proof.Method == ScimRepairMethod.Redeliver
            && (proof.AppliedResourceRevision != request.Last.ResourceRevision
                || proof.TargetExists == request.Last.Deleted))
        || stream.LastSequence != proof.ThroughSequence
        || stream.ConfirmedSequence != request.First.Sequence - 1;

    /// <summary>Retires the repaired effects, advances the stream past them and closes the recovery.</summary>
    private void FinishRepair(
        ScimCreateSession session,
        ScimRecoveryRecord record,
        ScimDeliveryStreamRecord stream,
        List<ScimDeliveryMessage> jobs,
        ScimRepairProof proof,
        ScimRepairRequest request,
        long now
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < jobs.Count; index++)
        {
            var job = jobs[index];
            job.State = proof.Method == ScimRepairMethod.Cancel
                ? ScimDeliveryState.Cancelled
                : ScimDeliveryState.Superseded;

            job.Uncertain = false;
            job.RecoveryId = record.Id;
            job.EvidenceId = proof.EvidenceId.ToString("N");
            job.Finished = now;
            job.Claim = null;
            if (_options.RetiredPayloadRetention == TimeSpan.Zero)
            {
                job.Payload = null;
            }

            Approve(session, job);
        }

        stream.ConfirmedSequence = request.Last.Sequence;
        stream.ConfirmedRevision = proof.AppliedResourceRevision ?? 0;
        stream.Tombstoned = !proof.TargetExists;
        stream.RecoveryId = null;
        session.Approve(Context.Entry(stream));
        record.Finished = now;
        record.Pending = false;
        record.NextEscalation = null;
        record.LastObstacle = null;
        record.Evidence = proof.EvidenceId.ToString("N");
        record.Incarnation = proof.TargetIncarnation.ToString("N");
        if (record.IncidentId is not null
            && !_options.ManualClearance)
        {
            Notice(
                session,
                record,
                jobs.Single(job => job.Id == record.ImpactMessage),
                ScimIncidentStage.Cleared,
                now,
                now);

            record.Cleared = now;
        }

        Change(session, record);
    }
}
