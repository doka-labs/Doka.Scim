namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Fails the admission commands of the nodes it is registered on the way an unreachable coordination store does,
/// until the case restores it. Every other command of the node keeps working.
/// </summary>
internal sealed class ScimAdmissionOutage : DbCommandInterceptor
{
    internal const string Detail = "Coordination store unreachable.";

    private volatile bool _armed;
    private int _failingUpdate;
    private volatile bool _reads;
    private volatile bool _updates;

    /// <summary>Starts failing the updates of the admission state and, unless told otherwise, its reads.</summary>
    internal void Begin(
        bool updatesOnly = false
    )
    {
        _reads = !updatesOnly;
        _updates = true;
    }

    /// <summary>Lets the next update of the admission state pass and fails every later one.</summary>
    internal void BeginAfterNextUpdate() => _armed = true;

    /// <summary>Fails only the update of the admission state with the given one-based position from now on.</summary>
    internal void FailUpdate(
        int position
    ) => Volatile.Write(ref _failingUpdate, position);

    internal void End()
    {
        Volatile.Write(ref _failingUpdate, 0);
        _armed = false;
        _reads = false;
        _updates = false;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfUnreachable(command, _reads);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfUnreachable(command, _updates || IsFailingUpdate(command));
        return ValueTask.FromResult(result);
    }

    private bool IsFailingUpdate(
        DbCommand command
    ) => Volatile.Read(ref _failingUpdate) > 0
        && command.CommandText.Contains(nameof(ScimAdmissionState), StringComparison.Ordinal)
        && Interlocked.Decrement(ref _failingUpdate) == 0;

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default
    )
    {
        if (_armed && command.CommandText.Contains(nameof(ScimAdmissionState), StringComparison.Ordinal))
        {
            _armed = false;
            _updates = true;
        }

        return ValueTask.FromResult(result);
    }

    private static void ThrowIfUnreachable(
        DbCommand command,
        bool failing
    )
    {
        if (failing && command.CommandText.Contains(nameof(ScimAdmissionState), StringComparison.Ordinal))
        {
            throw new StoreUnreachable();
        }
    }

    private sealed class StoreUnreachable : DbException
    {
        public StoreUnreachable() : base(Detail) { }
    }
}
