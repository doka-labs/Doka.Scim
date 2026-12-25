namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimAsyncStore<TContext>
{
    public async Task<int> PurgeSensitiveAsync(
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var now = _clock.GetUtcNow()
            .UtcTicks;

        var expired = DueInputs(_context.Set<ScimAsyncOperation>(), now);

        var ids = expired
            .OrderBy(row => row.SensitiveDeadline)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .Select(row => row.TransactionId);

        return await ScimCleanup
            .RunAsync(
                _context,
                statementCancellationToken => expired
                    .Where(row => ids.Contains(row.TransactionId))
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(row => row.SensitiveBody, (byte[]?)null),
                        statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ScimAsyncEvidence?> EvidenceAsync(
        string transactionId,
        ScimProvisioningScope scope,
        DateTimeOffset completedAfter,
        CancellationToken cancellationToken
    )
    {
        var cutoff = completedAfter.UtcTicks;
        var row = await _context
            .Set<ScimAsyncOperation>()
            .AsNoTracking()
            .Where(row => row.TransactionId == transactionId
                && row.Tenant == scope.TenantId
                && row.Source == scope.SourceId
                && row.Actor == scope.ActorId
                && row.Completed > cutoff
                && row.Status != null)
            .Select(row => new
            {
                row.TransactionId,
                row.Tenant,
                row.Source,
                row.Actor,
                row.ResourceType,
                row.CollectionKey,
                row.SubjectId,
                row.Method,
                row.Accepted,
                row.Started,
                row.Completed,
                row.Status,
                row.ResourceRevision,
                row.Reason,
                row.Directory,
                row.OriginalIndex,
                row.ExecutionOrder,
                row.DirectoryUri,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (row is null
            || row.TransactionId != transactionId
            || row.Tenant != scope.TenantId
            || row.Source != scope.SourceId
            || row.Actor != scope.ActorId)
        {
            return null;
        }

        return new ScimAsyncEvidence(
            transactionId,
            row.ResourceType,
            row.SubjectId,
            row.Method,
            new DateTimeOffset(row.Accepted, TimeSpan.Zero),
            new DateTimeOffset(row.Started ?? throw Incomplete(), TimeSpan.Zero),
            new DateTimeOffset(row.Completed ?? throw Incomplete(), TimeSpan.Zero),
            row.Status ?? throw Incomplete(),
            row.ResourceRevision,
            row.Reason,
            row.Directory is null
                ? null
                : BatchSlot(row.Directory, row.OriginalIndex, row.ExecutionOrder, row.DirectoryUri))
        {
            CollectionKey = row.CollectionKey,
        };
    }

    public async Task<int> PurgeEvidenceAsync(
        DateTimeOffset completedBefore,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var cutoff = completedBefore.UtcTicks;
        var rows = _context.Set<ScimAsyncOperation>();
        var ids = DueEvidence(rows, cutoff)
            .OrderBy(row => row.Completed)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .Select(row => row.TransactionId);

        var redacted = await ScimCleanup
            .RunAsync(
                _context,
                statementCancellationToken => rows
                    .Where(row => ids.Contains(row.TransactionId) && row.Completed <= cutoff)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(row => row.Status, (int?)null)
                            .SetProperty(row => row.ResourceRevision, (long?)null)
                            .SetProperty(row => row.Reason, (string?)null)
                            .SetProperty(row => row.Started, (long?)null),
                        statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        var removable = rows
            .Where(row => row.Revision == 2
                && row.Status == null
                && (row.Directory == null
                    || !rows.Any(sibling
                        => sibling.Directory == row.Directory && (sibling.Revision != 2 || sibling.Status != null))))
            .OrderBy(row => row.Completed)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .Select(row => row.TransactionId);

        await ScimCleanup
            .RunAsync(
                _context,
                statementCancellationToken => rows
                    .Where(row => removable.Contains(row.TransactionId))
                    .ExecuteDeleteAsync(statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        return redacted;
    }

    public async Task<int> PurgeAsync(
        DateTimeOffset completedBefore,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var threshold = completedBefore.UtcTicks;
        var ids = DueResults(_context.Set<ScimAsyncOperation>(), threshold)
            .OrderBy(row => row.Completed)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .Select(row => row.TransactionId);

        return await ScimCleanup
            .RunAsync(
                _context,
                statementCancellationToken => _context
                    .Set<ScimAsyncOperation>()
                    .Where(row => ids.Contains(row.TransactionId) && row.Revision == 1)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(row => row.Result, (byte[]?)null)
                            .SetProperty(row => row.Revision, 2),
                        statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ScimAsyncRetentionStatus> GetRetentionAsync(
        ScimAsyncOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        var now = _clock.GetUtcNow();
        var rows = _context
            .Set<ScimAsyncOperation>()
            .AsNoTracking();

        var inputs = await ScimDueRows
            .ReadAsync(
                DueInputs(rows, now.UtcTicks)
                    .Select(row => row.SensitiveDeadline),
                TimeSpan.Zero,
                cancellationToken)
            .ConfigureAwait(false);

        var results = await ScimDueRows
            .ReadAsync(
                DueResults(rows, (now - options.ResultLifetime).UtcTicks)
                    .Select(row => row.Completed),
                options.ResultLifetime,
                cancellationToken)
            .ConfigureAwait(false);

        var evidence = await ScimDueRows
            .ReadAsync(
                DueEvidence(rows, (now - options.HistoryLifetime).UtcTicks)
                    .Select(row => row.Completed),
                options.HistoryLifetime,
                cancellationToken)
            .ConfigureAwait(false);

        return new ScimAsyncRetentionStatus(
            inputs.Count,
            inputs.Oldest,
            results.Count,
            results.Oldest,
            evidence.Count,
            evidence.Oldest);
    }

    private static IQueryable<ScimAsyncOperation> DueInputs(
        IQueryable<ScimAsyncOperation> rows,
        long now
    ) => rows.Where(row => row.SensitiveBody != null && row.SensitiveDeadline <= now);

    private static IQueryable<ScimAsyncOperation> DueResults(
        IQueryable<ScimAsyncOperation> rows,
        long cutoff
    ) => rows.Where(row => row.Revision == 1 && row.Completed <= cutoff);

    private static IQueryable<ScimAsyncOperation> DueEvidence(
        IQueryable<ScimAsyncOperation> rows,
        long cutoff
    ) => rows.Where(row => row.Status != null && row.Completed <= cutoff);

    // WHY: The query selects completed rows with a status, and a completed operation was started first.
    private static InvalidOperationException Incomplete() => new("A completed asynchronous operation lacks its times.");
}
