namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private const int TextOrderPageSize = 128;

    /// <summary>
    ///     Rewrites the stored sort keys of every tenant and source in the text order this context is configured for.
    /// </summary>
    /// <remarks>
    ///     The host authorizes this call: it covers the whole database. All keys change in one transaction, and
    ///     concurrent writes wait or fail with HTTP 503. Hosts still configured for the previous order are rejected
    ///     afterwards, and cursors issued in that order are invalid. A repeated call changes nothing.
    /// </remarks>
    /// <param name="catalog">Declares every stored resource type and attribute.</param>
    /// <param name="cancellationToken">Cancels the rebuild and leaves every key unchanged.</param>
    /// <returns>The number of rewritten resources; zero when the stored order already matches.</returns>
    /// <exception cref="InvalidOperationException">The catalog does not cover a stored type or attribute.</exception>
    public async Task<long> RebuildTextOrderAsync(
        ScimResourceCatalog catalog,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var types = catalog.ResourceTypes.ToDictionary(type => type.Name, StringComparer.Ordinal);
        _context
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        RequireCleanUnit();
        try
        {
            return await ScimStoreExecution
                .RunAsync(
                    _context,
                    attemptCancellationToken => RebuildTextOrderUnitAsync(types, attemptCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (IsInventoryLockConflict(error) || IsInventoryLockWaitTimeout(error))
        {
            throw ScimTelemetry.Conflict(new RolledBackInventoryConflict(), "text_order");
        }
    }

    private async Task<long> RebuildTextOrderUnitAsync(
        Dictionary<string, ScimResourceTypeDefinition> types,
        CancellationToken cancellationToken
    )
    {
        await using var transaction = await _context
            .Database
            .BeginTransactionAsync(ScimRowLocking.StoreIsolation(_context), cancellationToken)
            .ConfigureAwait(false);

        var order = ScimTextOrderOptions.Of(_context);
        var stored = await ScimTextOrderRecord
            .ReadSharedAsync(_context, cancellationToken)
            .ConfigureAwait(false);

        if ((stored ?? ScimTextOrder.CodePoint) == order)
        {
            return 0;
        }

        // WHY: Every writer holds a shared lock on the order until it commits. Changing the order first waits for
        // those writers, and the reads below then see their rows.
        await ScimTextOrderRecord
            .RecordAsync(_context, order, cancellationToken)
            .ConfigureAwait(false);

        long rewritten = 0;
        string? last = null;
        while (true)
        {
            var resources = _context
                .Set<ScimResourceRecord>()
                .AsNoTracking();

            if (last is { } boundary)
            {
                resources = resources.Where(row => row.StorageKey.CompareTo(boundary) > 0);
            }

            var page = await resources
                .OrderBy(row => row.StorageKey)
                .Take(TextOrderPageSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (page.Count == 0)
            {
                break;
            }

            await RebuildResourceKeysAsync(page, order, cancellationToken)
                .ConfigureAwait(false);

            await RebuildAttributeKeysAsync(page, types, order, cancellationToken)
                .ConfigureAwait(false);

            rewritten += page.Count;
            last = page[^1].StorageKey;
        }

        await RebuildMemberTypeKeysAsync(order, cancellationToken)
            .ConfigureAwait(false);

        await transaction
            .CommitAsync(cancellationToken)
            .ConfigureAwait(false);

        return rewritten;
    }

    private async Task RebuildResourceKeysAsync(
        List<ScimResourceRecord> page,
        ScimTextOrder order,
        CancellationToken cancellationToken
    )
    {
        var prefixed = ScimIdOrderPrefix.IsMapped(_context.Model);
        foreach (var row in page)
        {
            row.PrepareTextOrder(order);
            await _context
                .Set<ScimResourceRecord>()
                .Where(target => target.StorageKey == row.StorageKey)
                .ExecuteUpdateAsync(
                    setters =>
                    {
                        setters
                            .SetProperty(target => target.IdSort, row.IdSort)
                            .SetProperty(target => target.IdBucket, row.IdBucket)
                            .SetProperty(target => target.ExternalSort, row.ExternalSort)
                            .SetProperty(target => target.ExternalBucket, row.ExternalBucket)
                            .SetProperty(target => target.MembershipPathBucket, row.MembershipPathBucket);

                        if (prefixed)
                        {
                            setters.SetProperty(target => target.IdOrderPrefix, row.IdOrderPrefix);
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task RebuildAttributeKeysAsync(
        List<ScimResourceRecord> page,
        Dictionary<string, ScimResourceTypeDefinition> types,
        ScimTextOrder order,
        CancellationToken cancellationToken
    )
    {
        var owners = page.ToDictionary(row => row.StorageKey, row => row.ResourceType, StringComparer.Ordinal);
        var keys = owners.Keys.ToArray();
        var attributes = await _context
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(row => keys.Contains(row.StorageKey)
                && (row.DataType == ScimAttributeType.Text || row.DataType == ScimAttributeType.Reference))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in attributes)
        {
            if (!types.TryGetValue(owners[row.StorageKey], out var type))
            {
                throw new InvalidOperationException("The catalog must cover every stored resource type.");
            }

            if (!ScimAttributeRepository.PrepareTextOrder(type, row, order))
            {
                continue;
            }

            await _context
                .Set<ScimAttributeRecord>()
                .Where(target => target.StorageKey == row.StorageKey && target.NodeNumber == row.NodeNumber)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(target => target.ScalarSortKey, row.ScalarSortKey)
                        .SetProperty(target => target.ScalarSortBucket, row.ScalarSortBucket),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Rewrites the case-exact member types, whose few distinct values repeat across all edges.</summary>
    private async Task RebuildMemberTypeKeysAsync(
        ScimTextOrder order,
        CancellationToken cancellationToken
    )
    {
        var matches = await _context
            .Set<ScimGroupMemberRecord>()
            .Where(edge => edge.ExactTypeMatch != null)
            .Select(edge => edge.ExactTypeMatch)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var match in matches)
        {
            var sort = ScimIdentitySearchKeys.SortMatched(match, order);
            var bucket = ScimIdentitySearchKeys.Bucket(sort);
            await _context
                .Set<ScimGroupMemberRecord>()
                .Where(edge => edge.ExactTypeMatch == match)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(edge => edge.ExactTypeSort, sort)
                        .SetProperty(edge => edge.ExactTypeBucket, bucket),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Runs a stage on stored resources after the check of the text order.</summary>
    private async Task<TResult> StageInTextOrderAsync<TResult>(
        ScimCreateSession session,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        CancellationToken cancellationToken
    )
    {
        await RequireTextOrderAsync(session, cancellationToken)
            .ConfigureAwait(false);

        return await stage(session, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Requires that the stored sort keys use the configured order before this unit writes any, and records the
    ///     order on the first write of an empty database. The unit calls this before it stages its first resource.
    /// </summary>
    private async Task RequireTextOrderAsync(
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var transaction = _context.Database.CurrentTransaction?.TransactionId
            ?? throw new InvalidOperationException("The text order requires the transaction of the write.");

        if (session.TextOrderTransaction == transaction)
        {
            return;
        }

        var configured = ScimTextOrderOptions.Of(_context);
        var stored = await ScimTextOrderRecord
            .ReadSharedAsync(_context, cancellationToken)
            .ConfigureAwait(false);

        if ((stored ?? ScimTextOrder.CodePoint) != configured)
        {
            if (stored is not null)
            {
                throw ScimTextOrderRecord.Mismatch();
            }

            await RecordFirstTextOrderAsync(configured, cancellationToken)
                .ConfigureAwait(false);
        }

        session.TextOrderTransaction = transaction;
    }

    private async Task RecordFirstTextOrderAsync(
        ScimTextOrder configured,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await ScimTextOrderRecord
                .RecordAsync(_context, configured, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbException error) when (error.SqlState?.StartsWith("23", StringComparison.Ordinal) == true)
        {
            // WHY: SQLSTATE class 23 is a violated key: another first writer recorded the order in between.
            throw ScimTelemetry.Conflict(new RolledBackInventoryConflict(), "text_order");
        }

        // WHY: The row is written before this read, so a writer of another order has either committed the resource
        // found here or waits for this unit.
        var existing = await ScimRowLocking
            .Shared(_context, _context.Set<ScimResourceRecord>())
            .Select(row => row.StorageKey)
            .Take(1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (existing.Count > 0)
        {
            throw ScimTextOrderRecord.Mismatch();
        }
    }
}
