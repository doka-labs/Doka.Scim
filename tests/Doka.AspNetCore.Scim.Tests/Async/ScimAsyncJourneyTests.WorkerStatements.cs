namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    /// <summary>The statements of the worker that write nothing but the claim of an operation.</summary>
    private enum ClaimStatement
    {
        Claim,
        Release,
    }

    /// <summary>
    ///     Counts the scans of the worker and the statements that record or withdraw a claim, holds the worker right
    ///     after one of them, and fails the creation of a user on request.
    /// </summary>
    private sealed class WorkerStatements : DbCommandInterceptor, IDbTransactionInterceptor
    {
        private const string Operations = "Async_ScimAsyncOperations";
        private readonly Lock _gate = new();
        private Pause? _claimCommit;
        private int _claims;
        private int _failingCreates;
        private Pause? _pause;
        private Pause? _pendingCheck;
        private int _releases;
        private int _remainingScans;
        private TaskCompletionSource? _scanned;

        /// <summary>Statements that recorded a claim and nothing else.</summary>
        internal int Claims => Volatile.Read(ref _claims);

        /// <summary>Statements that withdrew a claim and nothing else.</summary>
        internal int Releases => Volatile.Read(ref _releases);

        public async Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Interlocked.Exchange(ref _claimCommit, null) is { } reached)
            {
                reached.Reached.SetResult();
                await reached.Proceed.Task.WaitAsync(cancellationToken);
            }
        }

        /// <summary>Completes once the worker started that many further scans.</summary>
        internal Task ScansAsync(
            int scans
        )
        {
            lock (_gate)
            {
                _remainingScans = scans;
                _scanned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                return _scanned.Task;
            }
        }

        /// <summary>
        ///     Holds the worker under its permit right after the given further statement of that kind, or after the
        ///     commit of the transaction the statement ran in.
        /// </summary>
        internal (Task Reached, TaskCompletionSource Proceed) PauseAfter(
            ClaimStatement statement,
            int ordinal = 1
        )
        {
            var pause = new Pause(statement, ordinal);
            lock (_gate)
            {
                _pause = pause;
            }

            return (pause.Reached.Task, pause.Proceed);
        }

        /// <summary>Holds the worker right before its next look for the end of the pending work.</summary>
        internal (Task Reached, TaskCompletionSource Proceed) PauseBeforeThePendingCheck()
        {
            var pause = new Pause(ClaimStatement.Claim, 1);
            lock (_gate)
            {
                _pendingCheck = pause;
            }

            return (pause.Reached.Task, pause.Proceed);
        }

        /// <summary>Lets the next statement that creates a user fail like a lost database connection.</summary>
        internal void FailTheNextCreate() => Interlocked.Exchange(ref _failingCreates, 1);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            FailACreate(command);
            if (IsUpdateOfOperations(command)
                && command.CommandText.Contains("SET \"SensitiveBody\" = NULL", StringComparison.Ordinal))
            {
                lock (_gate)
                {
                    if (_scanned is not null
                        && --_remainingScans == 0)
                    {
                        _scanned.TrySetResult();
                    }
                }
            }

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            FailACreate(command);

            // The end of the pending work is the one read of the operations that takes the newest key first and
            // selects no request data.
            if (command.CommandText.StartsWith("SELECT", StringComparison.Ordinal)
                && command.CommandText.Contains(Operations, StringComparison.Ordinal)
                && command.CommandText.Contains(" DESC", StringComparison.Ordinal)
                && !command.CommandText.Contains(".\"Request\"", StringComparison.Ordinal))
            {
                Pause? reached;
                lock (_gate)
                {
                    reached = _pendingCheck;
                    _pendingCheck = null;
                }

                if (reached is not null)
                {
                    reached.Reached.SetResult();
                    await reached.Proceed.Task.WaitAsync(cancellationToken);
                }
            }

            return result;
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!IsUpdateOfOperations(command))
            {
                return result;
            }

            ClaimStatement statement;
            if (command.CommandText.Contains("SET \"Started\" = @", StringComparison.Ordinal))
            {
                statement = ClaimStatement.Claim;
                Interlocked.Increment(ref _claims);
            }
            else if (command.CommandText.Contains("SET \"Started\" = NULL", StringComparison.Ordinal))
            {
                statement = ClaimStatement.Release;
                Interlocked.Increment(ref _releases);
            }
            else
            {
                return result;
            }

            Pause? reached = null;
            lock (_gate)
            {
                if (_pause is { } pause
                    && pause.Statement == statement
                    && --pause.Remaining == 0)
                {
                    reached = pause;
                    _pause = null;
                }
            }

            if (reached is not null
                && command.Transaction is not null)
            {
                _claimCommit = reached;

                return result;
            }

            if (reached is not null)
            {
                reached.Reached.SetResult();
                await reached.Proceed.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        private static bool IsUpdateOfOperations(
            DbCommand command
        ) => command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal)
            && command.CommandText.Contains(Operations, StringComparison.Ordinal);

        private void FailACreate(
            DbCommand command
        )
        {
            if (command.CommandText.Contains("INSERT INTO \"Async_ScimUsers\"", StringComparison.Ordinal)
                && Interlocked.Exchange(ref _failingCreates, 0) == 1)
            {
                throw new InvalidOperationException("The database connection was lost.");
            }
        }

        private sealed class Pause
        {
            internal Pause(
                ClaimStatement statement,
                int remaining
            )
            {
                Statement = statement;
                Remaining = remaining;
            }

            internal ClaimStatement Statement { get; }
            internal int Remaining { get; set; }

            internal TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            internal TaskCompletionSource Proceed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
