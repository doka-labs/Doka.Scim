namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimManagementRecovery<TContext>
{
    /// <summary>
    ///     Revalidates and advances exactly one accepted target, durably recording its state or fencing a stale
    ///     acknowledgement.
    /// </summary>
    public async Task<ScimResumeProgress> AdvanceAsync(
        ScimProvisioningScope scope,
        Guid operationId,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        Validate(target);
        var key = PartKey(OperationKey(scope, operationId), target);
        try
        {
            return await _store
                .RunMutationAsync(
                    scope,
                    (session, unitCancellationToken) => AdvancePartAsync(
                        session,
                        scope,
                        target,
                        key,
                        unitCancellationToken),
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DbException
            or DbUpdateException
            or EfScimStore<TContext>.RolledBackInventoryConflict)
        {
            var winner = await ConfirmedProgressAsync(scope, target, key, cancellationToken)
                .ConfigureAwait(false);

            if (winner is null)
            {
                throw;
            }

            return winner;
        }
    }

    /// <summary>Reads the progress of a target that a concurrent worker already confirmed.</summary>
    private Task<ScimResumeProgress?> ConfirmedProgressAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        string key,
        CancellationToken cancellationToken
    ) => _store.RunObservationAsync(
        scope,
        async (_, unitCancellationToken) =>
        {
            await AuthorizeAsync(scope, target, unitCancellationToken)
                .ConfigureAwait(false);

            var part = await Db
                .Set<ScimResumePart>()
                .AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == key, unitCancellationToken)
                .ConfigureAwait(false);

            return part?.State == ScimResumeState.Confirmed
                && JsonSerializer.Deserialize<ScimResumeTarget>(part.Target) == target
                    ? Progress(part, target)
                    : null;
        },
        cancellationToken);

    private async Task<ScimResumeProgress> AdvancePartAsync(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        string key,
        CancellationToken cancellationToken
    )
    {
        // WHY: Concurrent workers must acquire the target's write lock before reading its state or current
        // authorization rows.
        await Db
            .Set<ScimResumePart>()
            .Where(part => part.Id == key)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(part => part.Revision, part => part.Revision),
                cancellationToken)
            .ConfigureAwait(false);

        session.BeginHostMapping();
        var area = await AuthorizeAsync(scope, target, cancellationToken)
            .ConfigureAwait(false);

        var row = await Db
            .Set<ScimResumePart>()
            .AsTracking()
            .SingleOrDefaultAsync(part => part.Id == key, cancellationToken)
            .ConfigureAwait(false);

        if (row is null
            || target != JsonSerializer.Deserialize<ScimResumeTarget>(row.Target))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotFound,
                null,
                "The requested recovery target was not accepted.");
        }

        if (row.State == ScimResumeState.Confirmed)
        {
            return Progress(row, target);
        }

        var before = row.Receipt;
        var receipt = row.Receipt is null
            ? null
            : JsonSerializer.Deserialize<ScimResumeResult>(row.Receipt);

        var current = await AnalyzeAsync(area, scope, target, receipt, cancellationToken)
            .ConfigureAwait(false);

        if (current.Blockers.Count != 0)
        {
            StageState(session, scope, row, before, ScimResumeState.Blocked, current.Blockers[0]);

            return Progress(row, target);
        }

        var effect = Guid.ParseExact(key.AsSpan(0, 32), "N");
        var applied = await area
            .ApplyAsync(
                Db,
                scope,
                effect,
                target,
                current,
                receipt,
                cancellationToken)
            .ConfigureAwait(false);

        if (!IsCompatible(applied, effect, target, current))
        {
            throw new InvalidOperationException("The target supplied an incompatible recovery result.");
        }

        if (applied.State != ScimResumeState.Blocked)
        {
            row.Receipt = JsonSerializer.Serialize(applied);
        }

        StageState(session, scope, row, before, applied.State, applied.Blocker);

        return Progress(row, target);
    }

    /// <summary>
    /// Requires an adapter result for this effect and incarnation that never moves revisions backwards; a confirmation
    /// needs a newer decision revision and evidence, a block needs a valid code.
    /// </summary>
    private static bool IsCompatible(
        ScimResumeResult applied,
        Guid effect,
        ScimResumeTarget target,
        ScimResumeAnalysis current
    ) => applied.OperationId == effect
        && applied.Incarnation == target.Incarnation
        && Enum.IsDefined(applied.State)
        && applied.State != ScimResumeState.Accepted
        && applied.DecisionRevision >= current.DecisionRevision
        && applied.TargetRevision >= current.TargetRevision
        && (applied.State != ScimResumeState.Confirmed
            || (applied.DecisionRevision > target.DecisionRevision
                && applied.Evidence is not null
                && applied.Evidence != Guid.Empty))
        && (applied.State != ScimResumeState.Blocked || Code(applied.Blocker));

    private void StageState(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        ScimResumePart row,
        string? before,
        ScimResumeState state,
        string? blocker
    )
    {
        if (state == row.State
            && row.Blocker == blocker
            && row.Receipt == before)
        {
            return;
        }

        row.State = state;
        row.Blocker = blocker;
        row.Actor = scope.ActorId;
        row.ChangedAt = _clock.GetUtcNow()
            .UtcTicks;

        row.Revision = checked(row.Revision + 1);
        session.Approve(Db.Entry(row));
        Record(session, row);
    }

    private async Task<ScimResumeAnalysis> AnalyzeAsync(
        IScimRecoveryArea<TContext> area,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        ScimResumeResult? pending,
        CancellationToken cancellationToken
    )
    {
        var current = pending is null
            ? await area
                .InspectAsync(Db, scope, target, cancellationToken)
                .ConfigureAwait(false)
            : await area
                .InspectPendingAsync(Db, scope, target, pending, cancellationToken)
                .ConfigureAwait(false);

        var blockers = current.Blockers.ToList();
        if (target.Action != ScimResumeAction.ResumeManagement)
        {
            if (area is IScimRecoveryCompensation<TContext> compensation)
            {
                blockers.AddRange(
                    await compensation
                        .CheckCompensationAsync(Db, scope, target, cancellationToken)
                        .ConfigureAwait(false));
            }
            else
            {
                blockers.Add("compensation-adapter");
            }
        }

        EnsureReadOnly();
        if (blockers.Any(code => !Code(code)))
        {
            throw new InvalidOperationException("The recovery adapter returned an invalid blocker code.");
        }

        if (target.Action == ScimResumeAction.ProvisionReplacement
            && pending is null)
        {
            if (current.Incarnation is not null)
            {
                blockers.Add("target-occupied");
            }
        }
        else if (current.Incarnation != target.Incarnation)
        {
            blockers.Add("target-incarnation");
        }

        if (current.Configuration != target.Configuration)
        {
            blockers.Add("configuration");
        }

        if (current.DecisionRevision != (pending?.DecisionRevision ?? target.DecisionRevision))
        {
            blockers.Add("decision-revision");
        }

        if (current.TargetRevision != (pending?.TargetRevision ?? target.TargetRevision))
        {
            blockers.Add("target-revision");
        }

        if (!current.PriorEffectsFenced)
        {
            blockers.Add("prior-effects-unresolved");
        }

        return current with
        {
            Blockers = blockers
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
        };
    }
}
