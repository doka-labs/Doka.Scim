namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Starts a write once a search has counted its matches and waits until the write starts or, for a host snapshot,
/// commits.
/// </summary>
internal sealed class ScimWriteAfterCount : DbCommandInterceptor
{
    private readonly Task _started;
    private readonly bool _waitForCommit;
    private readonly Func<CancellationToken, Task> _write;

    public ScimWriteAfterCount(
        Func<CancellationToken, Task> write,
        bool waitForCommit,
        Task started
    )
    {
        _write = write;
        _waitForCommit = waitForCommit;
        _started = started;
    }

    internal Task? Write { get; private set; }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default
    )
    {
        if (Write is null
            && command
                .CommandText
                .TrimStart()
                .StartsWith("SELECT COUNT", StringComparison.OrdinalIgnoreCase))
        {
            Write = Task.Run(() => _write(cancellationToken), cancellationToken);
            if (_waitForCommit)
            {
                await Write;
            }
            else
            {
                await Task
                    .WhenAny(_started, Write)
                    .WaitAsync(cancellationToken);
            }
        }

        return result;
    }
}

/// <summary>Signals the first transaction a context starts once armed.</summary>
internal sealed class ScimWriteTransactionStart : DbTransactionInterceptor
{
    internal bool Armed { get; set; }

    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection,
        TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default
    )
    {
        if (Armed)
        {
            Started.TrySetResult();
        }

        return new ValueTask<InterceptionResult<DbTransaction>>(result);
    }
}

/// <summary>Signals the first non-query command a context executes once armed.</summary>
internal sealed class ScimWriteCommand : DbCommandInterceptor
{
    internal bool Armed { get; set; }

    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        if (Armed)
        {
            Started.TrySetResult();
        }

        return new ValueTask<InterceptionResult<int>>(result);
    }
}
