namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Fails every commit of the selected units with a transient failure, by default before it reaches the database, and
/// counts those commits.
/// </summary>
internal sealed class ScimTransientCommitFailure : DbTransactionInterceptor
{
    private readonly Func<DbContext?, bool> _selects;
    private int _commits;

    public ScimTransientCommitFailure(
        Func<DbContext?, bool> selects
    )
    {
        _selects = selects;
    }

    /// <summary>Gets or sets whether selected commits are counted and fail; on by default.</summary>
    internal bool Armed { get; set; } = true;

    /// <summary>Gets whether the failure follows the commit, so the database keeps the unit's changes.</summary>
    internal bool AfterCommit { get; init; }

    /// <summary>Gets the number of selected commits that started.</summary>
    internal int Commits => Volatile.Read(ref _commits);

    /// <summary>Selects the commit of a provisioning write, which stages a journal entry; reads stage none.</summary>
    internal static bool ProvisioningWrite(
        DbContext? context
    ) => context
            ?.ChangeTracker
            .Entries<ScimJournalEntry>()
            .Any(row => row.State == EntityState.Added)
        == true;

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    )
    {
        if (!AfterCommit)
        {
            Fail(eventData.Context);
        }

        return ValueTask.FromResult(result);
    }

    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        if (AfterCommit)
        {
            Fail(eventData.Context);
        }

        return Task.CompletedTask;
    }

    private void Fail(
        DbContext? context
    )
    {
        if (Armed && _selects(context))
        {
            Interlocked.Increment(ref _commits);

            throw new ScimTransientFailure();
        }
    }
}
