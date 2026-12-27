namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimAsyncStore<TContext>
{
    public async Task<ScimAsyncPosition?> FindPendingEndAsync(
        ScimAsyncDueFilter filter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(filter);
        var operations = _context
            .Set<ScimAsyncOperation>()
            .AsNoTracking();

        var ready = Ready(operations, filter);
        var row = await Due(operations, filter)
            .Where(_ => ready.Any())
            .OrderByDescending(item => item.Accepted)
            .ThenByDescending(item => item.TransactionId)
            .Select(item => new
            {
                item.Accepted,
                item.TransactionId,
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null
            ? null
            : new ScimAsyncPosition(new DateTimeOffset(row.Accepted, TimeSpan.Zero), row.TransactionId);
    }

    public async Task<IReadOnlyList<ScimAsyncRecord>> ReadPendingWindowAsync(
        int maximum,
        ScimAsyncDueFilter filter,
        ScimAsyncPosition? after,
        ScimAsyncPosition? through,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        ArgumentNullException.ThrowIfNull(filter);
        var query = Ready(ReadableOperations(includeInput: true), filter);
        if (after is not null)
        {
            var ticks = after.Accepted.UtcTicks;
            query = query.Where(row
                => row.Accepted > ticks
                || (row.Accepted == ticks && row.TransactionId.CompareTo(after.TransactionId) > 0));
        }

        if (through is not null)
        {
            var ticks = through.Accepted.UtcTicks;
            query = query.Where(row
                => row.Accepted < ticks
                || (row.Accepted == ticks && row.TransactionId.CompareTo(through.TransactionId) <= 0));
        }

        var rows = await query
            .OrderBy(row => row.Accepted)
            .ThenBy(row => row.TransactionId)
            .Take(maximum)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(Record)
            .ToArray();
    }

    public async Task<bool> ClaimAsync(
        IReadOnlyList<ScimAsyncAttempt> attempts,
        DateTimeOffset provisional,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(attempts);
        if (attempts.Count == 0)
        {
            throw new ArgumentException("Expected at least one operation.", nameof(attempts));
        }

        var now = _clock.GetUtcNow()
            .UtcTicks;

        try
        {
            return attempts.Count == 1
                ? await ClaimOneAsync(attempts[0], true, now, provisional.UtcTicks, cancellationToken)
                    .ConfigureAwait(false)
                : await ScimStoreExecution
                    .RunAsync(
                        _context,
                        unitCancellationToken => ClaimTogetherAsync(
                            attempts,
                            now,
                            provisional.UtcTicks,
                            unitCancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimLockConflict.IsLost(_context, error))
        {
            // WHY: The engine rolled this claim back in favor of a concurrent change of the same operations.
            return false;
        }
    }

    public Task ReleaseClaimAsync(
        ScimAsyncAttempt attempt,
        DateTimeOffset due,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var ticks = due.UtcTicks;

        return Unchanged(attempt)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Started, (long?)null)
                    .SetProperty(row => row.NextAttempt, ticks),
                cancellationToken);
    }

    public Task PostponeAsync(
        ScimAsyncAttempt attempt,
        DateTimeOffset due,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var ticks = due.UtcTicks;
        var number = attempt.Number + 1;

        return Unchanged(attempt)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.NextAttempt, ticks)
                    .SetProperty(row => row.Attempts, number)
                    .SetProperty(row => row.Started, (long?)null),
                cancellationToken);
    }

    // WHY: A fixed order of the updates keeps two workers that claim the same component from waiting for each other.
    private async Task<bool> ClaimTogetherAsync(
        IReadOnlyList<ScimAsyncAttempt> attempts,
        long now,
        long provisional,
        CancellationToken cancellationToken
    )
    {
        await using var transaction = await _context
            .Database
            .BeginTransactionAsync(ScimRowLocking.StoreIsolation(_context), cancellationToken)
            .ConfigureAwait(false);

        foreach (var attempt in attempts.OrderBy(attempt => attempt.Intent.TransactionId, StringComparer.Ordinal))
        {
            if (!await ClaimOneAsync(attempt, attempt == attempts[0], now, provisional, cancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }
        }

        await transaction
            .CommitAsync(cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    // WHY: The claim leaves the revision alone, so it never conflicts with the commit of the terminal state, which
    // alone decides the outcome of concurrent attempts.
    private async Task<bool> ClaimOneAsync(
        ScimAsyncAttempt attempt,
        bool picked,
        long now,
        long provisional,
        CancellationToken cancellationToken
    )
    {
        long? started = now;
        var number = attempt.Number + 1;

        return await Unchanged(attempt)
                .Where(row => row.NextAttempt <= now || (!picked && row.Started == null))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Started, started)
                        .SetProperty(row => row.Attempts, number)
                        .SetProperty(row => row.NextAttempt, provisional),
                    cancellationToken)
                .ConfigureAwait(false)
            == 1;
    }

    /// <summary>Selects the operation while it is pending and in the state of the attempt.</summary>
    private IQueryable<ScimAsyncOperation> Unchanged(
        ScimAsyncAttempt attempt
    )
    {
        var transaction = attempt.Intent.TransactionId;
        var number = attempt.Number;
        var due = attempt.Due.UtcTicks;

        return _context
            .Set<ScimAsyncOperation>()
            .Where(row => row.TransactionId == transaction
                && row.Revision == 0
                && row.Attempts == number
                && row.NextAttempt == due);
    }

    private static IQueryable<ScimAsyncOperation> Due(
        IQueryable<ScimAsyncOperation> operations,
        ScimAsyncDueFilter filter
    )
    {
        var now = filter.DueBy.UtcTicks;

        return operations.Where(row => row.Revision == 0 && row.NextAttempt <= now);
    }

    /// <summary>
    ///     Selects the due operations that wait for no earlier part of their Bulk request, or on demand only those that
    ///     still do beyond the order.
    /// </summary>
    private IQueryable<ScimAsyncOperation> Ready(
        IQueryable<ScimAsyncOperation> operations,
        ScimAsyncDueFilter filter
    )
    {
        var ordered = filter.OrderedAfter.UtcTicks;
        var parts = _context.Set<ScimAsyncOperation>();

        if (filter.OnlyWaiting)
        {
            return Due(operations, filter)
                .Where(row => row.Directory != null
                    && row.Accepted <= ordered
                    && parts.Any(part => part.Directory == row.Directory
                        && part.Revision == 0
                        && part.ExecutionOrder < row.ExecutionOrder));
        }

        return Due(operations, filter)
            .Where(row => row.Directory == null
                || row.Accepted <= ordered
                || !parts.Any(part => part.Directory == row.Directory
                    && part.Revision == 0
                    && part.ExecutionOrder < row.ExecutionOrder));
    }
}
