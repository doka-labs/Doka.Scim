namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Runs a store unit that owns its transaction through the execution strategy of the host context.</summary>
/// <remarks>
///     EF Core rejects a transaction the caller opens itself while a retrying strategy is configured, such as one
///     enabled with <c>EnableRetryOnFailure</c>. The unit that owns the transaction therefore runs as a whole through
///     the strategy, and the strategy may start it again from the beginning. A unit that joins an existing transaction
///     never repeats work itself.
/// </remarks>
internal static class ScimStoreExecution
{
    /// <summary>Reports whether the execution strategy of the context starts failed units again.</summary>
    internal static bool HostRetries(
        DbContext context
    ) => context.Database.CreateExecutionStrategy()
        .RetriesOnFailure;

    /// <summary>
    ///     Runs the unit through the execution strategy of the context and returns its result. When the strategy gives
    ///     up, the last failure of the unit is rethrown unchanged, so the caller maps it like a single failure.
    /// </summary>
    /// <param name="context">The context whose strategy runs the unit.</param>
    /// <param name="unit">
    ///     Opens, uses and ends its own transaction; it must be able to run again from the start.
    /// </param>
    /// <param name="cancellationToken">Passed to every attempt.</param>
    internal static Task<TResult> RunAsync<TResult>(
        DbContext context,
        Func<CancellationToken, Task<TResult>> unit,
        CancellationToken cancellationToken
    ) => RunAsync(
        context,
        unit,
        static (run, attemptCancellationToken) => run(attemptCancellationToken),
        cancellationToken);

    /// <summary>
    ///     Runs the unit with its state through the execution strategy of the context and returns its result. When
    ///     the strategy gives up, the last failure of the unit is rethrown unchanged.
    /// </summary>
    /// <param name="context">The context whose strategy runs the unit.</param>
    /// <param name="state">
    ///     Passed to every attempt, so the unit captures nothing whose lifetime the caller owns.
    /// </param>
    /// <param name="unit">
    ///     Opens, uses and ends its own transaction; it must be able to run again from the start.
    /// </param>
    /// <param name="cancellationToken">Passed to every attempt.</param>
    internal static async Task<TResult> RunAsync<TState, TResult>(
        DbContext context,
        TState state,
        Func<TState, CancellationToken, Task<TResult>> unit,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await context
                .Database
                .CreateExecutionStrategy()
                .ExecuteAsync(state, unit, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimDatabaseFailure.IsCanceled(error, cancellationToken))
        {
            throw new OperationCanceledException(error.Message, error, cancellationToken);
        }
        catch (RetryLimitExceededException error) when (error.InnerException is { } last)
        {
            ExceptionDispatchInfo.Throw(last);
            throw;
        }
    }

    /// <summary>
    ///     Runs the unit through the execution strategy of the context, but never starts it again after an attempt
    ///     whose outcome may already be stored; that attempt's own failure is rethrown unchanged instead.
    /// </summary>
    /// <remarks>
    ///     EF Core calls the verification before each repetition. Rethrowing the failure there ends the strategy, so
    ///     an attempt that may have committed is not applied a second time and the caller keeps the original error.
    /// </remarks>
    /// <param name="context">The context whose strategy runs the unit.</param>
    /// <param name="unit">
    ///     Opens, uses and ends its own transaction; it must be able to run again from the start.
    /// </param>
    /// <param name="mayStartAgain">
    ///     Reports after a failed attempt whether the unit may run again from the start.
    /// </param>
    /// <param name="cancellationToken">Passed to every attempt.</param>
    internal static async Task<TResult> RunUnlessUnknownAsync<TResult>(
        DbContext context,
        Func<CancellationToken, Task<TResult>> unit,
        Func<bool> mayStartAgain,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var completed = await context
                .Database
                .CreateExecutionStrategy()
                .ExecuteAsync(
                    (Unit: unit, MayStartAgain: mayStartAgain, Failure: new StrongBox<ExceptionDispatchInfo?>()),
                    static async Task<Completion<TResult>?> (attempt, attemptCancellationToken) =>
                    {
                        try
                        {
                            return new Completion<TResult>(
                                await attempt
                                    .Unit(attemptCancellationToken)
                                    .ConfigureAwait(false));
                        }
                        catch (Exception error)
                        {
                            attempt.Failure.Value = ExceptionDispatchInfo.Capture(error);
                            throw;
                        }
                    },
                    static (attempt, _) =>
                    {
                        if (!attempt.MayStartAgain()
                            && attempt.Failure.Value is { } failure)
                        {
                            failure.Throw();
                        }

                        return Task.FromResult(new ExecutionResult<Completion<TResult>?>(false, null));
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: The strategy returns only the result of an attempt that succeeded, and such an attempt completes.
            return completed is { } done
                ? done.Value
                : throw new InvalidOperationException("A successful attempt carries its result.");
        }
        catch (Exception error) when (mayStartAgain() && ScimDatabaseFailure.IsCanceled(error, cancellationToken))
        {
            throw new OperationCanceledException(error.Message, error, cancellationToken);
        }
        catch (RetryLimitExceededException error) when (error.InnerException is { } last)
        {
            ExceptionDispatchInfo.Throw(last);
            throw;
        }
    }

    /// <summary>
    ///     Runs a read that owns its transaction, or needs none, and runs it again after a lost lock conflict, at most
    ///     four times. A conflict that persists is reported as a busy store.
    /// </summary>
    /// <remarks>
    ///     WHY: A read under serializable isolation takes shared locks, so an engine with row locks can end it in favor
    ///     of a concurrent writer. The read stored nothing and sees the outcome of the writer when it runs again. In a
    ///     transaction of the host the host repeats its whole unit, and a host strategy that retries has already
    ///     repeated the read.
    /// </remarks>
    /// <param name="context">The context that runs the read.</param>
    /// <param name="read">Reads only; it must be able to run again from the start.</param>
    /// <param name="cancellationToken">Ends the read and the waits between its repetitions.</param>
    internal static async Task<TResult> RepeatReadAsync<TResult>(
        DbContext context,
        Func<CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken
    )
    {
        for (var attempt = 0;; attempt++)
        {
            try
            {
                return await read(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (context.Database.CurrentTransaction is null
                && Transaction.Current is null
                && ScimLockConflict.IsLost(context, error))
            {
                ScimTelemetry.Conflict(error, "serialization");
                if (attempt == 4
                    || HostRetries(context))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "The provisioning inventory is busy.");
                }

                ScimTelemetry.Repeat("read");
                await ScimConflictBackoff
                    .DelayAsync(attempt, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Runs a read in a transaction of its own at the given isolation, through the execution strategy of the
    ///     context, and returns its result. A lost lock conflict repeats it as <see cref="RepeatReadAsync" /> says.
    /// </summary>
    /// <param name="context">The context that owns the transaction.</param>
    /// <param name="isolation">The isolation of the read transaction.</param>
    /// <param name="read">Reads only; it runs again from the start when the strategy repeats the unit.</param>
    /// <param name="cancellationToken">Passed to every attempt.</param>
    internal static Task<TResult> ReadAsync<TResult>(
        DbContext context,
        DbIsolationLevel isolation,
        Func<CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken
    ) => ReadAsync(
        context,
        isolation,
        read,
        static (run, attemptCancellationToken) => run(attemptCancellationToken),
        cancellationToken);

    /// <summary>
    ///     Runs a read with its state in a transaction of its own at the given isolation, through the execution
    ///     strategy of the context, and returns its result.
    /// </summary>
    /// <param name="context">The context that owns the transaction.</param>
    /// <param name="isolation">The isolation of the read transaction.</param>
    /// <param name="state">
    ///     Passed to every attempt, so the read captures nothing whose lifetime the caller owns.
    /// </param>
    /// <param name="read">Reads only; it runs again from the start when the strategy repeats the unit.</param>
    /// <param name="cancellationToken">Passed to every attempt.</param>
    internal static Task<TResult> ReadAsync<TState, TResult>(
        DbContext context,
        DbIsolationLevel isolation,
        TState state,
        Func<TState, CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken
    ) => RepeatReadAsync(
        context,
        repetitionCancellationToken => RunAsync(
            context,
            (Context: context, Isolation: isolation, State: state, Read: read),
            static async (unit, attemptCancellationToken) =>
            {
                await using var transaction = await unit
                    .Context
                    .Database
                    .BeginTransactionAsync(unit.Isolation, attemptCancellationToken)
                    .ConfigureAwait(false);

                var result = await unit
                    .Read(unit.State, attemptCancellationToken)
                    .ConfigureAwait(false);

                await transaction
                    .CommitAsync(attemptCancellationToken)
                    .ConfigureAwait(false);

                return result;
            },
            repetitionCancellationToken),
        cancellationToken);

    /// <summary>Carries the result of an attempt that ran to its end.</summary>
    private sealed record Completion<T>(T Value);
}
