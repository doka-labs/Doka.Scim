namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimJournal<TContext>
{
    public Task SetRetentionAsync(
        ScimProvisioningScope scope,
        TimeSpan retention,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, ScimJournalAction.ManageRetention, null, null);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retention, TimeSpan.Zero);

        return _store.RunMutationAsync(
            scope,
            async (session, unitCancellationToken) =>
            {
                Demand(scope, ScimJournalAction.ManageRetention, null, null);
                session.BeforeCommit += () => Demand(scope, ScimJournalAction.ManageRetention, null, null);
                var inventory = await ScimJournalInventory
                    .RequireAsync(_db, scope, session, unitCancellationToken)
                    .ConfigureAwait(false);

                if (inventory.RetentionTicks != retention.Ticks)
                {
                    inventory.RetentionTicks = retention.Ticks;
                    inventory.Revision = checked(inventory.Revision + 1);
                    session.Approve(_db.Entry(inventory));
                }

                return true;
            },
            null,
            cancellationToken);
    }

    public async Task<ScimJournalRetentionStatus> GetRetentionAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, ScimJournalAction.ManageRetention, null, null);
        var key = ScimJournalInventory.Key(scope);
        var now = _clock.GetUtcNow()
            .UtcTicks;

        var state = await _db
            .Set<ScimJournalInventory>()
            .AsNoTracking()
            .Where(row => row.Id == key && row.TenantId == scope.TenantId && row.SourceId == scope.SourceId)
            .Select(row => new
            {
                row.TenantId,
                row.SourceId,
                row.RetentionTicks,
                row.LastRemovalTicks,
                row.ExpiredRemoved,
                row.PrivacyRemoved,
                Due = _db
                    .Set<ScimJournalEntry>()
                    .LongCount(item
                        => item.InventoryDigest == row.Id && item.ChangedUtcTicks <= now - row.RetentionTicks),
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        Demand(scope, ScimJournalAction.ManageRetention, null, null);
        if (state is null)
        {
            return new ScimJournalRetentionStatus(ScimJournalInventory.DefaultRetention, 0, null, 0, 0);
        }

        if (state.TenantId != scope.TenantId
            || state.SourceId != scope.SourceId)
        {
            throw new InvalidOperationException("Invalid journal inventory.");
        }

        return new ScimJournalRetentionStatus(
            TimeSpan.FromTicks(state.RetentionTicks),
            state.Due,
            state.LastRemovalTicks is { } ticks
                ? new DateTimeOffset(ticks, TimeSpan.Zero)
                : null,
            state.ExpiredRemoved,
            state.PrivacyRemoved);
    }

    public Task<int> EraseAsync(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        int maximumEntries,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, ScimJournalAction.EraseResourceHistory, resourceType, resourceId);
        CheckBatch(maximumEntries);

        return _store.RunMutationAsync(
            scope,
            async (session, unitCancellationToken) =>
            {
                Demand(scope, ScimJournalAction.EraseResourceHistory, resourceType, resourceId);
                session.BeforeCommit += () => Demand(
                    scope,
                    ScimJournalAction.EraseResourceHistory,
                    resourceType,
                    resourceId);

                var inventory = await ScimJournalInventory
                    .RequireAsync(_db, scope, session, unitCancellationToken)
                    .ConfigureAwait(false);

                return await RemoveAsync(
                        inventory,
                        Resource(scope, resourceType, resourceId),
                        session,
                        maximumEntries,
                        resourceType,
                        unitCancellationToken)
                    .ConfigureAwait(false);
            },
            null,
            cancellationToken);
    }

    public async Task<int> PurgeDueAsync(
        int maximumEntries,
        CancellationToken cancellationToken
    )
    {
        CheckBatch(maximumEntries);
        var now = _clock.GetUtcNow()
            .UtcTicks;

        var due = await (from entry in _db
                    .Set<ScimJournalEntry>()
                    .AsNoTracking()
                join inventory in _db
                    .Set<ScimJournalInventory>()
                    .AsNoTracking() on entry.InventoryDigest equals inventory.Id
                where entry.ChangedUtcTicks <= now - inventory.RetentionTicks
                orderby entry.ChangedUtcTicks
                select new
                {
                    inventory.TenantId,
                    inventory.SourceId,
                })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (due is null)
        {
            return 0;
        }

        var scope = new ScimProvisioningScope(due.TenantId, due.SourceId, "scim-journal-retention");

        // WHY: Several instances clean the same store. The stage only reads and removes rows, so the instance that
        // loses the inventory row repeats its batch at once instead of failing the whole pass.
        return await _store
            .RunReplayableMutationAsync(
                scope,
                async (session, unitCancellationToken) =>
                {
                    var inventory = await ScimJournalInventory
                        .RequireAsync(_db, scope, session, unitCancellationToken)
                        .ConfigureAwait(false);

                    var cutoff = _clock.GetUtcNow()
                            .UtcTicks
                        - inventory.RetentionTicks;

                    var rows = _db
                        .Set<ScimJournalEntry>()
                        .Where(row => row.InventoryDigest == inventory.Id && row.ChangedUtcTicks <= cutoff);

                    return await RemoveAsync(inventory, rows, session, maximumEntries, null, unitCancellationToken)
                        .ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<int> RemoveAsync(
        ScimJournalInventory inventory,
        IQueryable<ScimJournalEntry> rows,
        ScimCreateSession session,
        int maximumEntries,
        string? resourceType,
        CancellationToken cancellationToken
    )
    {
        var entries = await rows
            .OrderBy(row => row.ChangedUtcTicks)
            .ThenBy(row => row.StorageKey)
            .ThenBy(row => row.Revision)
            .Take(maximumEntries)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        entries.RemoveAll(row
            => resourceType is not null && !string.Equals(resourceType, row.ResourceType, StringComparison.Ordinal));

        foreach (var row in entries)
        {
            if (row.TenantId != inventory.TenantId
                || row.SourceId != inventory.SourceId)
            {
                throw new InvalidOperationException("Invalid journal scope.");
            }

            session.Approve(_db.Remove(row));
        }

        if (entries.Count > 0)
        {
            inventory.Revision = checked(inventory.Revision + 1);
            inventory.LastRemovalTicks = _clock.GetUtcNow()
                .UtcTicks;

            if (resourceType is not null)
            {
                inventory.PrivacyRemoved = checked(inventory.PrivacyRemoved + entries.Count);
            }
            else
            {
                inventory.ExpiredRemoved = checked(inventory.ExpiredRemoved + entries.Count);
            }

            session.Approve(_db.Entry(inventory));
        }

        return entries.Count;
    }
}
