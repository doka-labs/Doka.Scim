namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    /// <summary>Inspects delivery and dependency state without exposing payload or cross-inventory existence.</summary>
    public async Task<ScimTargetDeliveryStatus?> InspectAsync(
        ScimProvisioningScope administrator,
        string messageId,
        IScimTargetAdministration authority,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(messageId);
        ArgumentNullException.ThrowIfNull(authority);
        if (!SameInventory(administrator))
        {
            return null;
        }

        var row = await Message(messageId)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (row is null
            || !authority.CanInspect(administrator, row.Operation()))
        {
            return null;
        }

        var stream = await Context
            .Set<ScimDeliveryStreamRecord>()
            .AsNoTracking()
            .SingleAsync(item => item.Id == row.Stream, cancellationToken)
            .ConfigureAwait(false);

        var blocked = row.Sequence > stream.ConfirmedSequence + 1
            || await Context
                .Set<ScimDeliveryDependency>()
                .AsNoTracking()
                .AnyAsync(
                    link => link.Message == row.Id
                        && !Context
                            .Set<ScimDeliveryStreamRecord>()
                            .Any(required => required.Id == link.Requires
                                && required.ConfirmedRevision >= link.MinimumRevision
                                && (!link.RequireLive || !required.Tombstoned)),
                    cancellationToken)
                .ConfigureAwait(false);

        var recoveryId = row.RecoveryId ?? stream.RecoveryId;
        var repair = recoveryId is null
            ? null
            : await Context
                .Set<ScimRecoveryRecord>()
                .AsNoTracking()
                .Where(repair => repair.Id == recoveryId)
                .Select(item => new
                {
                    item.IncidentId,
                    item.LastObstacle,
                    item.Attempts,
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

        var transitions = await Context
            .Set<ScimDeliveryTransitionRecord>()
            .AsNoTracking()
            .Where(transition => transition.Message == row.Id)
            .OrderBy(transition => transition.Number)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new ScimTargetDeliveryStatus(
            row.Operation(),
            row.State.ToString(),
            row.Attempts,
            row.OutcomeReason,
            Time(row.FirstAttempt),
            Time(row.Finished),
            row.Payload is not null,
            blocked,
            row.Uncertain,
            recoveryId,
            repair?.IncidentId,
            repair?.LastObstacle,
            repair?.Attempts ?? 0)
        {
            EvidenceId = row.EvidenceId,
            Transitions = transitions
                .Select(transition => transition.Public())
                .ToArray(),
        };
    }

    /// <summary>Resolves an uncertain outcome only upon independently verified target completion and fencing of older
    /// effects.</summary>
    public async Task<bool> ReconcileAppliedAsync(
        ScimProvisioningScope administrator,
        string messageId,
        IScimTargetAdministration authority,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(messageId);
        ArgumentNullException.ThrowIfNull(authority);
        if (!SameInventory(administrator))
        {
            return false;
        }

        var row = await Message(messageId)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (row is null
            || !authority.CanReconcile(administrator, row.Operation())
            || row.State != ScimDeliveryState.Unknown)
        {
            return false;
        }

        var proof = await authority
            .VerifyAppliedAsync(row.Operation(), cancellationToken)
            .ConfigureAwait(false);

        if (proof is null
            || proof.MessageId != row.Id
            || proof.Sequence != row.Sequence
            || proof.EvidenceId == Guid.Empty)
        {
            return false;
        }

        return await RunTargetMutationAsync(
                administrator,
                (session, unitCancellationToken) => ReconcileInSessionAsync(
                    session,
                    administrator,
                    messageId,
                    row,
                    authority,
                    proof,
                    unitCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> ReconcileInSessionAsync(
        ScimCreateSession session,
        ScimProvisioningScope administrator,
        string messageId,
        ScimDeliveryMessage row,
        IScimTargetAdministration authority,
        ScimVerifiedTargetEffect proof,
        CancellationToken cancellationToken
    )
    {
        if (!await EnsureCurrentPolicyAsync(session, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        var current = await Message(messageId)
            .AsTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (current is null
            || current.Version != row.Version
            || current.State != ScimDeliveryState.Unknown
            || !authority.CanReconcile(administrator, current.Operation()))
        {
            return false;
        }

        var stream = await Context
            .Set<ScimDeliveryStreamRecord>()
            .AsTracking()
            .SingleAsync(item => item.Id == current.Stream, cancellationToken)
            .ConfigureAwait(false);

        if (stream.ConfirmedSequence + 1 != current.Sequence)
        {
            return false;
        }

        if (stream.RecoveryId is { } recoveryId)
        {
            var repair = await Context
                .Set<ScimRecoveryRecord>()
                .AsTracking()
                .SingleAsync(item => item.Id == recoveryId, cancellationToken)
                .ConfigureAwait(false);

            if (repair.IncidentId is not null
                || repair.Claim is not null)
            {
                return false;
            }

            repair.Finished = _clock.GetUtcNow()
                .UtcTicks;

            repair.Pending = false;
            repair.Evidence = proof.EvidenceId.ToString("N");
            Change(session, repair);
            stream.RecoveryId = null;
        }

        ConfirmReconciled(session, stream, current, proof);

        return true;
    }

    private void ConfirmReconciled(
        ScimCreateSession session,
        ScimDeliveryStreamRecord stream,
        ScimDeliveryMessage current,
        ScimVerifiedTargetEffect proof
    )
    {
        stream.ConfirmedSequence = current.Sequence;
        stream.ConfirmedRevision = current.ResourceRevision ?? stream.ConfirmedRevision;
        stream.Tombstoned = current.Deleted;
        session.Approve(Context.Entry(stream));
        current.State = ScimDeliveryState.Confirmed;
        current.Uncertain = false;
        current.OutcomeReason = "verified-target-effect";
        current.EvidenceId = proof.EvidenceId.ToString("N");
        current.Finished = _clock.GetUtcNow()
            .UtcTicks;

        if (_options.PayloadRetention == TimeSpan.Zero)
        {
            current.Payload = null;
        }

        Approve(session, current);
    }

    private IQueryable<ScimDeliveryMessage> Message(
        string id
    ) => Context
        .Set<ScimDeliveryMessage>()
        .Where(row => row.Pipeline == _pipeline && row.Id == id);

    private bool SameInventory(
        ScimProvisioningScope admin
    ) => admin.TenantId == _profile.Tenant && admin.SourceId == _profile.Source;

    private static DateTimeOffset? Time(
        long? ticks
    ) => ticks.HasValue
        ? new DateTimeOffset(ticks.Value, TimeSpan.Zero)
        : null;
}
