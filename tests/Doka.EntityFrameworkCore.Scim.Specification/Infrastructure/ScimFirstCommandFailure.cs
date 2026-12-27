namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Fails the first commands whose text matches, by default one, with the given failure and counts every match.
/// </summary>
internal sealed class ScimFirstCommandFailure : DbCommandInterceptor
{
    private readonly ConcurrentQueue<DbContext?> _contexts = new();
    private readonly Func<DbException> _failure;
    private readonly int _failures;
    private readonly Func<string, bool> _matches;
    private int _count;

    public ScimFirstCommandFailure(
        Func<string, bool> matches,
        Func<DbException> failure,
        int failures = 1
    )
    {
        _matches = matches;
        _failure = failure;
        _failures = failures;
    }

    /// <summary>Gets or sets whether matching commands are counted and the first one fails; on by default.</summary>
    internal bool Armed { get; set; } = true;

    /// <summary>Gets the number of matching commands, including the failed one.</summary>
    internal int Matches => Volatile.Read(ref _count);

    /// <summary>
    /// Gets the context of each matching command in order; a unit started again by an execution strategy keeps its
    /// context, while a new unit of work uses another one.
    /// </summary>
    internal IReadOnlyList<DbContext?> Contexts => _contexts.ToArray();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Inspect(command, eventData.Context);

        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Inspect(command, eventData.Context);

        return ValueTask.FromResult(result);
    }

    private void Inspect(
        DbCommand command,
        DbContext? context
    )
    {
        if (!Armed
            || !_matches(command.CommandText))
        {
            return;
        }

        _contexts.Enqueue(context);
        if (Interlocked.Increment(ref _count) <= _failures)
        {
            throw _failure();
        }
    }
}
