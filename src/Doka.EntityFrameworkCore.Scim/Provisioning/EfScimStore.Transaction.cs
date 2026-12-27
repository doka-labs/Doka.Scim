namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    internal Task<TResult> RunMutationAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        IReadOnlyList<(string Resource, string Link)>? accountKeys,
        CancellationToken cancellationToken
    ) => RunUnitAsync(
        scope,
        stage,
        true,
        null,
        scope.EntraConnectionId is not null && accountKeys is not null,
        accountKeys,
        null,
        null,
        cancellationToken);

    // WHY: Engines with row locks end the losing writer of two concurrent units with a serialization failure or a
    // deadlock where an engine with one writer lets it wait. A caller opts in only for a stage that is idempotent and
    // whose host callbacks only read: the unit was rolled back before its commit, so running the stage again lets
    // the loser observe the winner instead of reporting a busy store. A host strategy that retries on failure already
    // starts the whole unit again, so this loop then stays out of the way.
    internal async Task<TResult> RunReplayableMutationAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        CancellationToken cancellationToken
    ) => await RepeatRolledBackUnitAsync(
            "mutation",
            unitCancellationToken => RunMutationAsync(scope, stage, null, unitCancellationToken),
            cancellationToken)
        .ConfigureAwait(false);

    internal Task<TResult> RunProfileMutationAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        CancellationToken cancellationToken
    ) => RunUnitAsync(
        scope,
        stage,
        true,
        null,
        true,
        null,
        null,
        null,
        cancellationToken);

    // WHY: Under serializable isolation a read takes shared locks, so an engine with row locks can end an observation
    // as the victim of a deadlock with a concurrent writer. The observation persists nothing, so reading again after
    // the rollback sees the writer's outcome instead of reporting a busy store. A host strategy that retries on
    // failure already starts the whole unit again, so this loop then stays out of the way.
    internal async Task<TResult> RunObservationAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        CancellationToken cancellationToken
    ) => await RepeatRolledBackUnitAsync(
            "observation",
            unitCancellationToken => RunUnitAsync(
                scope,
                stage,
                false,
                null,
                false,
                null,
                null,
                null,
                unitCancellationToken),
            cancellationToken)
        .ConfigureAwait(false);

    /// <summary>
    ///     Runs a unit again after a conflict that rolled it back, unless the host strategy already does.
    /// </summary>
    private async Task<TResult> RepeatRolledBackUnitAsync<TResult>(
        string kind,
        Func<CancellationToken, Task<TResult>> unitAsync,
        CancellationToken cancellationToken
    )
    {
        var session = _context.GetService<ScimCreateSession>();
        for (var attempt = 0;; attempt++)
        {
            try
            {
                return await unitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (RolledBackInventoryConflict) when (attempt < 4
                && !session.IsQuarantined
                && !ScimStoreExecution.HostRetries(_context))
            {
                ScimTelemetry.Repeat(kind);
                await ScimConflictBackoff
                    .DelayAsync(attempt, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private Task<TResult> RunUnitAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        bool persist,
        ScimResourceTypeDefinition? type,
        bool lockCompatibility,
        IReadOnlyList<(string Resource, string Link)>? accountKeys,
        ScimCreateTypeBindings? catalog,
        MembershipWriteLock? membershipLock,
        CancellationToken cancellationToken
    ) => RunUnitAsync(
        scope,
        stage,
        persist,
        type,
        lockCompatibility,
        accountKeys,
        catalog,
        membershipLock,
        InventoryLock.None,
        null,
        cancellationToken);

    /// <summary>
    ///     Runs a stage that changes the existing resource with the given id, after locking its row before the first
    ///     ordinary read of the unit.
    /// </summary>
    private Task<TResult> RunTargetUnitAsync<TResult>(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        IReadOnlyList<(string Resource, string Link)>? accountKeys,
        MembershipWriteLock? membershipLock,
        CancellationToken cancellationToken
    ) => RunUnitAsync(
        scope,
        (session, unitCancellationToken) => StageInTextOrderAsync(session, stage, unitCancellationToken),
        true,
        type,
        false,
        accountKeys,
        null,
        membershipLock,
        InventoryLock.None,
        ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id),
        cancellationToken);

    /// <summary>
    ///     Runs a writing stage that decides over the values every writer of its scope stores, such as an activation
    ///     that scans them, after locking the inventory rows of that scope exclusively.
    /// </summary>
    internal Task<TResult> RunInventoryMutationAsync<TResult>(
        ScimProvisioningScope scope,
        bool allSources,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        CancellationToken cancellationToken
    ) => RunUnitAsync(
        scope,
        (session, unitCancellationToken) => StageInTextOrderAsync(session, stage, unitCancellationToken),
        true,
        null,
        false,
        null,
        null,
        null,
        allSources
            ? InventoryLock.AllSources
            : InventoryLock.Source,
        null,
        cancellationToken);

    // WHY: The catch clauses are one ordered classification of a failed unit. Each filter relies on the clauses
    // before it, so they stay together even though the method is long.
    private async Task<TResult> RunUnitAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        bool persist,
        ScimResourceTypeDefinition? type,
        bool lockCompatibility,
        IReadOnlyList<(string Resource, string Link)>? accountKeys,
        ScimCreateTypeBindings? catalog,
        MembershipWriteLock? membershipLock,
        InventoryLock inventory,
        string? target,
        CancellationToken cancellationToken
    )
    {
        var session = _context.GetService<ScimCreateSession>();
        session.ThrowIfQuarantined();
        lockCompatibility |= type is not null
            && (scope.EntraConnectionId is not null
                || IsUser(type)
                || IsGroup(type)
                || type.BaseSchema.Id == ScimDeviceSchemas.Device.Id);

        var locks = new UnitLocks(
            lockCompatibility,
            accountKeys,
            catalog,
            membershipLock,
            inventory,
            target,
            KeyLocksOf(scope));

        var started = false;
        using var activity = ScimTelemetry.StartUnit(type);
        try
        {
            // WHY: The mapping below stays outside the strategy so a retrying host strategy sees the raw transient
            // failure of an attempt. Each attempt starts from a fresh session, as the unit's own replay loops do. A
            // quarantined session marks an attempt whose outcome may be stored, so that attempt never runs again.
            return await ScimStoreExecution
                .RunUnlessUnknownAsync(
                    _context,
                    attemptCancellationToken =>
                    {
                        // WHY: Only a session this unit started is reset; a concurrent operation keeps its state.
                        if (started)
                        {
                            session.Finish();
                            started = false;
                        }

                        session.Start();
                        started = true;
                        RequireCleanUnit();

                        return WriteUnitAsync(
                            session,
                            scope,
                            stage,
                            persist,
                            type,
                            locks,
                            attemptCancellationToken);
                    },
                    () => !session.IsQuarantined,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimTelemetry.Failed(activity, error))
        {
            throw;
        }
        catch (DbUpdateConcurrencyException error) when (error.Entries.Any(entry => entry.Entity is ScimResourceRecord))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.PreconditionFailed,
                null,
                "The resource revision has changed.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // WHY: Only the resource revision is a version the client can hold. A stale token on shared state, such as
            // a local account two sources project, is the same conflict that a serializable engine reports as a
            // serialization failure, so it gets the same retryable answer.
            throw ScimTelemetry.Conflict(new RolledBackStateConflict(), "stale_token");
        }
        catch (Exception error) when (session.RolledBack && IsInventoryLockWaitTimeout(error))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The provisioning inventory lock wait expired.");
        }
        catch (Exception error) when (session.RolledBack
            && (error is DbUpdateException
                || (error is InvalidOperationException { InnerException: DbUpdateException }
                    && IsInventoryLockConflict(error)))
            && (session.NameClaim is not null
                || session.AttributeClaims.Count > 0
                || session.ReservationKeys.Count > 0))
        {
            await DiagnoseRolledBackClaimsAsync(session, scope, error, cancellationToken)
                .ConfigureAwait(false);

            throw;
        }
        catch (DbUpdateException error) when (session is { RolledBack: true, OwnedDeletionRestrictions.Count: > 0 }
            && !IsInventoryLockConflict(error))
        {
            // WHY: A foreign key can refuse an owned deletion that the host approved on an older snapshot. Only a
            // committed row behind such a key turns the database failure into the ownership conflict.
            await ScimOwnedDeletionRestriction
                .ThrowIfAnyHoldsAsync(_context, session.OwnedDeletionRestrictions, cancellationToken)
                .ConfigureAwait(false);

            throw;
        }
        catch (Exception error) when (session.RolledBack
            && error is DbException or DbUpdateException or InvalidOperationException or AggregateException
            && IsInventoryLockConflict(error))
        {
            throw ScimTelemetry.Conflict(new RolledBackInventoryConflict(), "serialization");
        }
        finally
        {
            if (started)
            {
                session.Finish();
            }
        }
    }

    private async Task<TResult> WriteUnitAsync<TResult>(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        bool persist,
        ScimResourceTypeDefinition? type,
        UnitLocks locks,
        CancellationToken cancellationToken
    )
    {
        var active = session.AsyncExecution;
        if (active is null)
        {
            return await WriteTransactionAsync(stage, session, persist, scope, locks, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!persist)
        {
            throw new InvalidOperationException("Administrative observation cannot join a queued SCIM mutation.");
        }

        var committed = await WriteTransactionAsync(
                (owner, unitCancellationToken) => StageQueuedAsync(
                    owner,
                    active,
                    stage,
                    scope,
                    type,
                    unitCancellationToken),
                session,
                true,
                scope,
                locks,
                cancellationToken)
            .ConfigureAwait(false);

        active.Committed = true;

        return committed;
    }

    /// <summary>
    ///     Turns a rolled-back write whose identity, attribute or user name claim lost to a committed winner into the
    ///     matching conflict; returns when no committed claim explains the failure.
    /// </summary>
    private async Task DiagnoseRolledBackClaimsAsync(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        Exception error,
        CancellationToken cancellationToken
    )
    {
        // WHY: A serializable loser can roll back before the winner publishes its ID reservation.
        var busy = IsInventoryLockConflict(error);
        var attempts = busy && session.ReservationKeys.Count > 0
            ? 5
            : 1;

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (await ScimIdentityReservation
                .CommittedCollisionAsync(_context, session.ReservationKeys, cancellationToken)
                .ConfigureAwait(false))
            {
                throw ScimIdentityReservation.Collision();
            }

            if (attempt + 1 < attempts)
            {
                await ScimConflictBackoff
                    .DelayAsync(attempt, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (session.AttributeClaims.Count > 0
            && await ScimUniqueAttributes
                .CommittedConflictAsync(_context, session.AttributeClaims, cancellationToken)
                .ConfigureAwait(false))
        {
            throw ScimUniqueAttributes.Conflict();
        }

        if (session.NameClaim is { } user)
        {
            var duplicate = await (from row in _context
                        .Set<ScimUser>()
                        .AsNoTracking()
                    join identity in _context
                        .Set<ScimResourceRecord>()
                        .AsNoTracking() on row.StorageKey equals identity.StorageKey
                    where row.ScopedNameKey == user.ScopedNameKey && row.StorageKey != user.StorageKey
                    select new
                    {
                        row.ComparisonKey,
                        identity.TenantId,
                        identity.SourceId,
                    })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (duplicate is not null
                && string.Equals(duplicate.ComparisonKey, user.ComparisonKey, StringComparison.Ordinal)
                && string.Equals(duplicate.TenantId, scope.TenantId, StringComparison.Ordinal)
                && string.Equals(duplicate.SourceId, scope.SourceId, StringComparison.Ordinal))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    ScimErrorKeywords.Uniqueness,
                    "The user name is already assigned.");
            }
        }

        if (busy)
        {
            throw ScimTelemetry.Conflict(new RolledBackInventoryConflict(), "serialization");
        }

        await ScimOwnedDeletionRestriction
            .ThrowIfAnyHoldsAsync(_context, session.OwnedDeletionRestrictions, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Refuses a context with pending host changes or an open transaction, and detaches the rows of earlier units.
    /// </summary>
    internal void RequireCleanUnit()
    {
        _context.ChangeTracker.DetectChanges();
        if (_context.ChangeTracker.HasChanges()
            || _context.Database.CurrentTransaction is not null
            || Transaction.Current is not null
            || _context.Database.GetEnlistedTransaction() is not null)
        {
            throw new InvalidOperationException(
                "A synchronous SCIM write needs a clean host unit of work and its own commit boundary.");
        }

        foreach (var entry in _context
            .ChangeTracker
            .Entries()
            .Where(entry => ScimCreateSession.IsOwned(entry.Entity) || entry.Entity is ScimIdentityReservation)
            .ToArray())
        {
            entry.State = EntityState.Detached;
        }
    }

    /// <summary>
    /// Runs a stage for a queued asynchronous mutation: the stage must keep the original collection binding and
    /// return its original target, and the completion is recorded in the same transaction.
    /// </summary>
    private async Task<TResult> StageQueuedAsync<TResult>(
        ScimCreateSession owner,
        ScimAsyncExecution active,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition? type,
        CancellationToken cancellationToken
    )
    {
        var operation = await active
            .Begin(scope, cancellationToken)
            .ConfigureAwait(false);

        if (type is null
            || type.Name != operation.ResourceType
            || operation.CollectionKey != ScimScopedKey.ForCollection(type))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The original asynchronous collection binding has changed.");
        }

        var result = await stage(owner, cancellationToken)
            .ConfigureAwait(false);

        var snapshot = result as ScimResourceSnapshot;
        if (!ReturnsQueuedTarget(active, result, snapshot, operation))
        {
            throw new InvalidOperationException("The asynchronous mutation returned a different target.");
        }

        if (snapshot is not null)
        {
            snapshot = _devices.ForCompletion(scope, type, snapshot);
            if (scope.CompletionCheck is { } check)
            {
                owner.AddCommitCheck(commitCancellationToken => check(snapshot, commitCancellationToken));
            }
        }

        await active
            .CompleteAsync(operation, snapshot, type, cancellationToken)
            .ConfigureAwait(false);

        return result;
    }

    private static bool ReturnsQueuedTarget<TResult>(
        ScimAsyncExecution active,
        TResult result,
        ScimResourceSnapshot? snapshot,
        ScimAsyncOperation operation
    )
    {
        if (active.Intent.Method == ScimHttpMethods.Delete)
        {
            return result is true;
        }

        return snapshot is not null
            && snapshot
                .Resource
                .GetProperty(ScimAttributeNames.Id)
                .GetString()
            == operation.SubjectId;
    }

    /// <summary>The locks and type bindings one provisioning unit takes before its stage runs.</summary>
    private readonly record struct UnitLocks(
        bool Compatibility,
        IReadOnlyList<(string Resource, string Link)>? AccountKeys,
        ScimCreateTypeBindings? Catalog,
        MembershipWriteLock? Membership,
        InventoryLock Inventory,
        string? Target,
        string[]? Keys
    )
    {
        /// <summary>Reports whether the unit takes any lock before its stage runs.</summary>
        internal bool Any => Compatibility
            || AccountKeys is not null
            || Catalog?.HasWitnesses == true
            || Membership is not null
            || Inventory != InventoryLock.None
            || Target is not null
            || Keys is not null;
    }

    /// <summary>The exclusive lock a unit takes on the inventory rows before its first ordinary read.</summary>
    private enum InventoryLock
    {
        /// <summary>No inventory lock.</summary>
        None,

        /// <summary>The inventory row of the unit's tenant and source.</summary>
        Source,

        /// <summary>Every inventory row of the store.</summary>
        AllSources,
    }

    internal class RolledBackInventoryConflict : ScimProtocolException
    {
        public RolledBackInventoryConflict() : base(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "The provisioning inventory is busy.") { }
    }

    /// <summary>A rolled back unit whose concurrency token on store state other than a resource was stale.</summary>
    internal sealed class RolledBackStateConflict : RolledBackInventoryConflict;

    private readonly record struct MembershipWriteLock;
}
