namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    internal async Task EnsurePolicyFenceAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        // WHY: Commit an inactive coordination row before the first scan so concurrent writers can lock an existing key
        // on every supported store.
        var key = ScimEntraBindingState.Key(scope);
        var rows = _context.Set<ScimEntraBindingState>();
        if (await rows
            .AsNoTracking()
            .AnyAsync(row => row.StorageKey == key, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await RunMutationAsync(
                    scope,
                    async (session, unitCancellationToken) =>
                    {
                        if (!await rows
                            .AnyAsync(row => row.StorageKey == key, unitCancellationToken)
                            .ConfigureAwait(false))
                        {
                            session.Approve(_context.Add(new ScimEntraBindingState(key)));
                        }

                        return true;
                    },
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            if (!await rows
                .AsNoTracking()
                .AnyAsync(row => row.StorageKey == key, cancellationToken)
                .ConfigureAwait(false))
            {
                throw;
            }
        }
    }

    private async Task<IDbContextTransaction> BeginProvisioningTransactionAsync(
        ScimProvisioningScope scope,
        bool persist,
        UnitLocks locks,
        CancellationToken cancellationToken
    )
    {
        var bootstrap = await NeedsBootstrapAsync(scope, persist, locks.Catalog, cancellationToken)
            .ConfigureAwait(false);

        for (var attempt = 1;; attempt++)
        {
            var transaction = await _context
                .Database
                .BeginTransactionAsync(ScimRowLocking.StoreIsolation(_context), cancellationToken)
                .ConfigureAwait(false);

            if (!bootstrap
                && !locks.Any)
            {
                return transaction;
            }

            try
            {
                if (!await LockProvisioningRowsAsync(scope, locks, bootstrap, cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (attempt >= 5)
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.ServiceUnavailable,
                            null,
                            "The provisioning inventory is busy.");
                    }

                    await transaction
                        .DisposeAsync()
                        .ConfigureAwait(false);

                    // WHY: The first switch to the bootstrap locks is a mode change and runs at once. Missing rows
                    // under the bootstrap locks mean a concurrent writer interfered, so that repetition waits.
                    if (bootstrap)
                    {
                        await ScimConflictBackoff
                            .DelayAsync(attempt - 1, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    bootstrap = true;
                    continue;
                }

                return transaction;
            }
            catch (Exception error) when (IsInventoryLockConflict(error))
            {
                // WHY: A serializable writer may have started before the preceding lock holder committed. No decision
                // or host effect has run yet.
                await transaction
                    .DisposeAsync()
                    .ConfigureAwait(false);

                // WHY: A retrying host strategy starts the whole unit again; repeating here as well would multiply
                // the attempts.
                if (ScimStoreExecution.HostRetries(_context))
                {
                    throw;
                }

                if (attempt >= 5)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "The provisioning inventory is busy.");
                }

                await ScimConflictBackoff
                    .DelayAsync(attempt - 1, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                await transaction
                    .DisposeAsync()
                    .ConfigureAwait(false);

                throw;
            }
        }
    }

    /// <summary>Reports whether the transaction must take the journal bootstrap lock; on MySQL the create catalog
    /// also finds its witnesses here, before the transaction starts.</summary>
    private async Task<bool> NeedsBootstrapAsync(
        ScimProvisioningScope scope,
        bool persist,
        ScimCreateTypeBindings? catalog,
        CancellationToken cancellationToken
    )
    {
        var bootstrap = persist
            && _context.Database.ProviderName == "Doka.EntityFrameworkCore.MySql"
            && await ScimJournalInventory
                .NeedsBootstrapAsync(_context, scope, cancellationToken)
                .ConfigureAwait(false);

        if (catalog is not null
            && _context.Database.ProviderName == "Doka.EntityFrameworkCore.MySql")
        {
            await catalog
                .FindWitnessesAsync(_context, scope, cancellationToken)
                .ConfigureAwait(false);

            bootstrap |= catalog.NeedsBootstrap;
        }

        return bootstrap;
    }

    /// <summary>Takes the requested provisioning locks in their fixed order inside the open transaction; returns
    /// false, before the group and account locks, when the catalog witnesses could not be pinned.</summary>
    private async Task<bool> LockProvisioningRowsAsync(
        ScimProvisioningScope scope,
        UnitLocks locks,
        bool bootstrap,
        CancellationToken cancellationToken
    )
    {
        if (bootstrap)
        {
            await ScimJournalInventory
                .LockBootstrapAsync(_context, scope, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Under repeatable read the snapshot of a transaction starts with its first ordinary read. The inventory
        // lock is taken before any such read, so everything the unit reads afterwards includes the writers that held
        // the shared lock until their commit.
        if (locks.Inventory != InventoryLock.None)
        {
            await LockInventoryAsync(scope, locks.Inventory, cancellationToken)
                .ConfigureAwait(false);
        }

        if (locks.Compatibility)
        {
            await ScimEntraBindingState
                .LockAsync(_context, scope, cancellationToken)
                .ConfigureAwait(false);
        }

        if (locks.Membership.HasValue
            && _context.Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite")
        {
            await ScimMembershipGeneration
                .LockAsync(_context, scope, cancellationToken)
                .ConfigureAwait(false);
        }

        if (locks.Catalog is { HasWitnesses: true }
            && !await locks
                .Catalog
                .PinWitnessesAsync(_context, scope, cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        // WHY: A unit that changes an existing resource locks its row, so a concurrent change of the same resource
        // waits and then works on the committed state instead of failing at its write. SQLite already owns the writer
        // slot.
        if (locks.Target is { } target
            && _context.Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite")
        {
            await LockSourceRowAsync(typeof(ScimResourceRecord), target, cancellationToken)
                .ConfigureAwait(false);
        }

        if (locks.AccountKeys is { } keys)
        {
            await LockAccountSourceAsync(keys, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: This is the first ordinary read of the unit. Under repeatable read it starts the snapshot, so it comes
        // after every lock and the unit reads what the preceding lock holders committed.
        if (locks.Compatibility)
        {
            await ScimEntraBindingState
                .RequireRequestedAsync(_context, scope, cancellationToken)
                .ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    ///     Locks the inventory row of the source, or every inventory row, exclusively for a unit that decides over the
    ///     values all writers of that scope store.
    /// </summary>
    private async Task LockInventoryAsync(
        ScimProvisioningScope scope,
        InventoryLock inventory,
        CancellationToken cancellationToken
    )
    {
        var key = ScimJournalInventory.Key(scope);
        var rows = _context.Set<ScimJournalInventory>();
        await ScimRowLocking
            .Exclusive(
                _context,
                inventory == InventoryLock.AllSources
                    ? rows
                    : rows.Where(row => row.Id == key))
            .Select(row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private bool IsInventoryLockConflict(
        Exception error
    ) => DatabaseCauses(error)
        .Any(IsSerializationConflict);

    /// <summary>Gets the database errors behind a failure, through wrapping and aggregated exceptions.</summary>
    /// <remarks>
    /// Npgsql can wrap the provider error in both an execution-strategy and a SaveChanges exception. A graph read
    /// that fails reports the failures of its workspace cleanup beside its own error; in a transaction the engine
    /// aborted, they follow from the first one.
    /// </remarks>
    private static IEnumerable<DbException> DatabaseCauses(
        Exception error
    )
    {
        var pending = new Stack<Exception>();
        pending.Push(error);
        while (pending.TryPop(out var current))
        {
            if (current is DbException database)
            {
                yield return database;
            }

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.Reverse())
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }

    // WHY: SqlClient reports no SQLSTATE; it records the engine error number of the first error under
    // HelpLink.EvtID. SQL Server rolls back the whole transaction of a deadlock victim (1205).
    // https://github.com/dotnet/SqlClient/blob/main/src/Microsoft.Data.SqlClient/src/Microsoft/Data/SqlClient/SqlException.cs
    // https://learn.microsoft.com/en-us/sql/relational-databases/errors-events/mssqlserver-1205-database-engine-error
    internal bool IsSerializationConflict(
        DbException error
    ) => error.SqlState is "40001" or "40P01"
        || (_context.Database.ProviderName == "Doka.EntityFrameworkCore.MySql"
            && error.Data["Server Error Code"] is 1020 or 1213)
        || (_context.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer"
            && error.Data["HelpLink.EvtID"] is "1205");

    private bool IsInventoryLockWaitTimeout(
        Exception error
    ) => _context.Database.ProviderName == "Doka.EntityFrameworkCore.MySql"
        && DatabaseCauses(error)
            .Any(database => database.Data["Server Error Code"] is 1205);
}
