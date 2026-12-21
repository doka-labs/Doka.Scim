namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Fails the first matching read with a serialization conflict and the failure of a later statement in the aborted
/// transaction side by side, as Graph reports a read that lost the conflict and then failed to clean up.
/// </summary>
internal sealed class ScimAggregatedConflict : DbCommandInterceptor
{
    private readonly Func<string, bool> _matches;
    private int _count;

    public ScimAggregatedConflict(
        Func<string, bool> matches
    )
    {
        _matches = matches;
    }

    /// <summary>Gets or sets whether the next matching read fails; on by default.</summary>
    internal bool Armed { get; set; } = true;

    /// <summary>Gets the number of failed reads.</summary>
    internal int Failures => Volatile.Read(ref _count);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        if (Armed && _matches(command.CommandText))
        {
            Armed = false;
            Interlocked.Increment(ref _count);

            throw new AggregateException(new ScimSerializationConflict(), new ScimAbortedTransaction());
        }

        return ValueTask.FromResult(result);
    }

    /// <summary>The error a statement gets in a transaction an earlier failure aborted.</summary>
    private sealed class ScimAbortedTransaction : DbException
    {
        public ScimAbortedTransaction() : base("The test transaction is aborted.") { }

        public override string SqlState => "25P02";
    }
}
