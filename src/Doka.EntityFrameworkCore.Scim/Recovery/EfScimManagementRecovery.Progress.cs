namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimManagementRecovery<TContext>
{
    /// <summary>
    ///     Reads currently authorized target progress by operation ID, including outstanding and blocked parts after
    ///     restart.
    /// </summary>
    public Task<IReadOnlyList<ScimResumeProgress>> ReadAsync(
        ScimProvisioningScope scope,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);

        return _store.RunObservationAsync<IReadOnlyList<ScimResumeProgress>>(
            scope,
            async (session, unitCancellationToken) =>
            {
                session.BeginHostMapping();
                var key = OperationKey(scope, operationId);
                var rows = await Db
                    .Set<ScimResumePart>()
                    .AsNoTracking()
                    .Where(row => row.Operation == key)
                    .OrderBy(row => row.Id)
                    .ToArrayAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                var progress = new List<ScimResumeProgress>(rows.Length);
                foreach (var row in rows)
                {
                    var target = ScimJsonValues.Required<ScimResumeTarget>(row.Target);
                    await AuthorizeAsync(scope, target, unitCancellationToken)
                        .ConfigureAwait(false);

                    progress.Add(Progress(row, target));
                }

                EnsureReadOnly();

                return progress;
            },
            cancellationToken);
    }

    /// <summary>
    ///     Reads one target's ordered administrative transitions after current authorization. The exclusive revision
    ///     supports bounded paging.
    /// </summary>
    public Task<IReadOnlyList<ScimResumeChange>> HistoryAsync(
        ScimProvisioningScope scope,
        Guid operationId,
        ScimResumeTarget target,
        long afterRevision,
        int count,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        Validate(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(afterRevision, -1L);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

        return _store.RunObservationAsync<IReadOnlyList<ScimResumeChange>>(
            scope,
            async (session, unitCancellationToken) =>
            {
                session.BeginHostMapping();
                await AuthorizeAsync(scope, target, unitCancellationToken)
                    .ConfigureAwait(false);

                var operation = OperationKey(scope, operationId);
                var part = PartKey(operation, target);
                var accepted = await Db
                    .Set<ScimResumePart>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(row => row.Id == part, unitCancellationToken)
                    .ConfigureAwait(false);

                if (accepted is null
                    || target != JsonSerializer.Deserialize<ScimResumeTarget>(accepted.Target))
                {
                    return [];
                }

                var reason = await Db
                    .Set<ScimResumeOperation>()
                    .Where(row => row.Id == operation)
                    .Select(row => row.Reason)
                    .SingleAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                var rows = await Db
                    .Set<ScimResumeTransition>()
                    .AsNoTracking()
                    .Where(row => row.Part == part && row.Revision > afterRevision)
                    .OrderBy(row => row.Revision)
                    .Take(count)
                    .ToArrayAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                return rows
                    .Select(row => new ScimResumeChange(
                        reason,
                        row.Actor,
                        new DateTimeOffset(row.ChangedAt, TimeSpan.Zero),
                        row.Revision,
                        row.State,
                        row.Blocker,
                        row.Receipt is null
                            ? null
                            : JsonSerializer.Deserialize<ScimResumeResult>(row.Receipt)))
                    .ToArray();
            },
            cancellationToken);
    }
}
