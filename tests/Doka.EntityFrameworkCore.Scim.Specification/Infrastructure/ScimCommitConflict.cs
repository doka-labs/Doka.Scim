namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed class ScimCommitConflict : DbTransactionInterceptor
{
    private readonly bool _afterCommit;

    public ScimCommitConflict(
        bool afterCommit
    )
    {
        _afterCommit = afterCommit;
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    )
    {
        if (!_afterCommit)
        {
            FailMutation(eventData.Context);
        }

        return new ValueTask<InterceptionResult>(result);
    }

    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        if (_afterCommit)
        {
            FailMutation(eventData.Context);
        }

        return Task.CompletedTask;
    }

    private static void FailMutation(
        DbContext? context
    )
    {
        if (context
                ?.ChangeTracker
                .Entries<ScimJournalEntry>()
                .Any(row => row.State == EntityState.Added)
            == true)
        {
            throw new SerializationFailure();
        }
    }

    private sealed class SerializationFailure : DbException
    {
        public override string SqlState => "40001";
    }
}
