namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Holds the first two transactions of the contexts it intercepts until both have started, so two writers really
/// overlap.
/// </summary>
internal sealed class ScimConcurrentStarts : DbTransactionInterceptor
{
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _started;

    public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection,
        TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default
    )
    {
        // WHY: SQLite takes the writer slot inside BEGIN. Two immediate write transactions cannot both reach
        // TransactionStarted.
        if (eventData.Context?.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            await MeetAsync(cancellationToken);
        }

        return result;
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default
    )
    {
        if (eventData.Context?.Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite")
        {
            await MeetAsync(cancellationToken);
        }

        return result;
    }

    // WHY: A hang guard only; a writer that never starts fails the case after 15 seconds instead of blocking it.
    private Task MeetAsync(
        CancellationToken cancellationToken
    )
    {
        if (Interlocked.Increment(ref _started) == 2)
        {
            _both.TrySetResult();
        }

        return _both.Task.WaitAsync(cancellationToken);
    }
}
