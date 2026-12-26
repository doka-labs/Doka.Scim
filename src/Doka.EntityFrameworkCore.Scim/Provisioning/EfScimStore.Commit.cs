namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private async Task<TResult> WriteTransactionAsync<TResult>(
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        ScimCreateSession session,
        bool persist,
        ScimProvisioningScope scope,
        UnitLocks locks,
        CancellationToken cancellationToken
    )
    {
        var before = _context
            .ChangeTracker
            .Entries()
            .Select(entry => entry.Entity)
            .ToHashSet(ReferenceEqualityComparer.Instance);

        var evidence = scope.TransactionEvidence;
        var transaction = await BeginUnitTransactionAsync(scope, persist, locks, cancellationToken)
            .ConfigureAwait(false);

        await using var tx = transaction;
        session.Bind(tx);
        evidence?.Observe(ScimTransactionOutcome.Unknown);
        TResult result;
        string? transactionNumber;
        try
        {
            result = await stage(session, cancellationToken)
                .ConfigureAwait(false);

            if (!persist)
            {
                session.AllowTransactionEnd();
                await tx
                    .RollbackAsync(CancellationToken.None)
                    .ConfigureAwait(false);

                evidence?.Observe(ScimTransactionOutcome.RolledBack);
                RestoreTracker(before);

                return result;
            }

            await PrepareCommitAsync(session, scope, cancellationToken)
                .ConfigureAwait(false);

            transactionNumber = await ReadTransactionNumberAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimDatabaseFailure.IsCanceled(error, cancellationToken))
        {
            await RollBackFailedUnitAsync(tx, session, evidence, before)
                .ConfigureAwait(false);

            throw CanceledUnit(error, cancellationToken);
        }
        catch
        {
            // WHY: Every failure before the commit, including non-exception objects, ends the transaction here;
            // the original failure is always rethrown.
            await RollBackFailedUnitAsync(tx, session, evidence, before)
                .ConfigureAwait(false);

            throw;
        }

        ExceptionDispatchInfo? rolledBack;
        try
        {
            rolledBack = await CommitUnitAsync(tx, session, transactionNumber)
                .ConfigureAwait(false);

            if (rolledBack is null)
            {
                evidence?.Observe(ScimTransactionOutcome.Committed);
                _context.ChangeTracker.AcceptAllChanges();
            }
        }
        catch
        {
            // WHY: A failure at or after the commit leaves the stored outcome unknown, so the session is quarantined
            // and the original failure is rethrown.
            session.Quarantine();
            throw;
        }

        if (rolledBack is not null)
        {
            session.RolledBack = true;
            evidence?.Observe(ScimTransactionOutcome.RolledBack);
            RestoreTracker(before);
            if (session.HostMappingStarted
                && before.Count > 0)
            {
                // WHY: Restoring scalar values cannot prove that arbitrary host navigation graphs returned to their
                // prior shape.
                session.Quarantine();
            }

            rolledBack.Throw();
        }

        Announce(session.CommitNotices);

        return result;
    }

    private static void Announce(
        List<Action> notices
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < notices.Count; index++)
        {
            try
            {
                notices[index]();
            }
            catch (AggregateException)
            {
                // WHY: ILogger throws this type when a log provider of the host fails. The unit is committed, so the
                // failure must not reach the caller, who would report the write as failed.
                // https://learn.microsoft.com/dotnet/core/extensions/logging/overview
            }
        }
    }

    private async Task<IDbContextTransaction> BeginUnitTransactionAsync(
        ScimProvisioningScope scope,
        bool persist,
        UnitLocks locks,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await BeginProvisioningTransactionAsync(scope, persist, locks, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimDatabaseFailure.IsCanceled(error, cancellationToken))
        {
            throw CanceledUnit(error, cancellationToken);
        }
        catch (Exception error) when (IsInventoryLockWaitTimeout(error))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The provisioning inventory lock wait expired.");
        }
    }

    private static OperationCanceledException CanceledUnit(
        Exception error,
        CancellationToken cancellationToken
    ) => new("The provisioning unit was canceled before its commit.", error, cancellationToken);

    /// <summary>Saves the staged changes and runs every commit check before the commit itself.</summary>
    private async Task PrepareCommitAsync(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        session.AllowSave();
        _context.ChangeTracker.DetectChanges();
        await _context
            .SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        await session
            .ValidateCommitAsync(cancellationToken)
            .ConfigureAwait(false);

        if (scope.SubjectCommitCheck is { } check)
        {
            await check(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Once the commit starts it must finish so the outcome is known; it takes no token and commits with
    // CancellationToken.None.
    /// <summary>
    ///     Commits the unit; returns nothing once committed, or the commit failure of a unit whose rollback is proven.
    /// </summary>
    private async Task<ExceptionDispatchInfo?> CommitUnitAsync(
        IDbContextTransaction tx,
        ScimCreateSession session,
        string? transactionNumber
    )
    {
        session.AllowTransactionEnd();
        try
        {
            await tx
                .CommitAsync(CancellationToken.None)
                .ConfigureAwait(false);

            return null;
        }
        catch (Exception error) when (IsInventoryLockConflict(error) || IsInventoryLockWaitTimeout(error))
        {
            if (await IsRolledBackAtCommitAsync(tx, transactionNumber, error)
                .ConfigureAwait(false))
            {
                return ExceptionDispatchInfo.Capture(error);
            }

            // WHY: EF commit callbacks can also fail after persistence. Without proof of the rollback, a conflict at
            // this boundary cannot authorize replay.
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The provisioning commit could not be confirmed.");
        }
        catch (Exception error)
        {
            ScimDatabaseFailure.MarkUnconfirmedCommit(error);
            throw;
        }
    }

    /// <summary>
    ///     Reads the number of the open PostgreSQL transaction, or returns null on every other database.
    /// </summary>
    /// <remarks>
    ///     WHY: Only PostgreSQL reports a lost conflict as late as at the COMMIT, when the transaction can no longer be
    ///     asked for its number.
    /// </remarks>
    private async Task<string?> ReadTransactionNumberAsync(
        CancellationToken cancellationToken
    )
    {
        if (_context.Database.ProviderName != "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            return null;
        }

        var numbers = await _context
            .Database
            .SqlQueryRaw<string>("SELECT pg_current_xact_id()::text AS \"Value\"")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return numbers.Single();
    }

    /// <summary>
    ///     Reports whether PostgreSQL rolled a unit back whose commit ended with a serialization failure or deadlock.
    /// </summary>
    /// <remarks>
    ///     WHY: PostgreSQL rolls back a transaction whose COMMIT ends with a serialization failure, but a commit
    ///     callback can also fail after persistence with such an error. The recorded status of the transaction tells
    ///     the two apart. A failed read proves nothing.
    ///     https://www.postgresql.org/docs/current/mvcc-serialization-failure-handling.html
    ///     https://www.postgresql.org/docs/current/functions-info.html
    /// </remarks>
    private async Task<bool> IsRolledBackAtCommitAsync(
        IDbContextTransaction tx,
        string? transactionNumber,
        Exception error
    )
    {
        if (transactionNumber is null
            || !ScimLockConflict
                .Causes(error)
                .Any(cause => cause.SqlState is "40001" or "40P01"))
        {
            return false;
        }

        await tx
            .DisposeAsync()
            .ConfigureAwait(false);

        try
        {
            // WHY: The status is null once PostgreSQL has discarded it, and the read must not fail for that.
            var states = await _context
                .Database
                .SqlQueryRaw<string>("SELECT coalesce(pg_xact_status({0}::xid8), '') AS \"Value\"", transactionNumber)
                .ToListAsync(CancellationToken.None)
                .ConfigureAwait(false);

            return states.Single() == "aborted";
        }
        catch (DbException)
        {
            return false;
        }
    }

    // WHY: Rolling back a failed unit is cleanup that must finish even after the caller cancelled; it takes no
    // token and rolls back with CancellationToken.None.
    /// <summary>
    ///     Rolls back a failed unit and restores the host tracker; a failed rollback or a host mapping that may have
    ///     changed navigation graphs quarantines the session.
    /// </summary>
    private async Task RollBackFailedUnitAsync(
        IDbContextTransaction tx,
        ScimCreateSession session,
        ScimTransactionEvidence? evidence,
        HashSet<object> before
    )
    {
        try
        {
            session.AllowTransactionEnd();
            await tx
                .RollbackAsync(CancellationToken.None)
                .ConfigureAwait(false);

            session.RolledBack = true;
            evidence?.Observe(ScimTransactionOutcome.RolledBack);
            RestoreTracker(before);
        }
        catch
        {
            // WHY: A failed rollback leaves the tracker state unknown; the session is quarantined and the
            // rollback failure is rethrown.
            session.Quarantine();
            throw;
        }

        if (session.HostMappingStarted
            && before.Count > 0)
        {
            // WHY: Restoring scalar values cannot prove that arbitrary host navigation graphs returned to their
            // prior shape.
            session.Quarantine();
        }
    }

    private void RestoreTracker(
        HashSet<object> before
    )
    {
        foreach (var entry in _context
            .ChangeTracker
            .Entries()
            .ToArray())
        {
            if (!before.Contains(entry.Entity))
            {
                entry.State = EntityState.Detached;
            }
            else if (entry.State != EntityState.Unchanged)
            {
                entry.CurrentValues.SetValues(entry.OriginalValues);
                entry.State = EntityState.Unchanged;
            }
        }
    }
}
