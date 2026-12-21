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

        var expired = _context
            .Set<ScimAsyncOperation>()
            .Where(row => row.SensitiveBody != null && row.SensitiveDeadline <= now);

        var ids = expired
            .OrderBy(row => row.SensitiveDeadline)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .Select(row => row.TransactionId);

        return await expired
            .Where(row => ids.Contains(row.TransactionId))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.SensitiveBody, (byte[]?)null),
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
        var ids = rows
            .Where(row => row.Status != null && row.Completed <= cutoff)
            .OrderBy(row => row.Completed)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .Select(row => row.TransactionId);

        var redacted = await rows
            .Where(row => ids.Contains(row.TransactionId) && row.Completed <= cutoff)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, (int?)null)
                    .SetProperty(row => row.ResourceRevision, (long?)null)
                    .SetProperty(row => row.Reason, (string?)null)
                    .SetProperty(row => row.Started, (long?)null),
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

        await rows
            .Where(row => removable.Contains(row.TransactionId))
            .ExecuteDeleteAsync(cancellationToken)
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
        var ids = _context
            .Set<ScimAsyncOperation>()
            .Where(row => row.Revision == 1 && row.Completed <= threshold)
            .OrderBy(row => row.Completed)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .Select(row => row.TransactionId);

        return await _context
            .Set<ScimAsyncOperation>()
            .Where(row => ids.Contains(row.TransactionId) && row.Revision == 1)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Result, (byte[]?)null)
                    .SetProperty(row => row.Revision, 2),
                cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: The query selects completed rows with a status, and a completed operation was started first.
    private static InvalidOperationException Incomplete() => new("A completed asynchronous operation lacks its times.");
}
