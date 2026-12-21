namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Holds the first unit of a race at its first command that matches, arms the decision gate and lets the command run
/// once the second unit has reached its decision.
/// </summary>
/// <remarks>
/// The held command is the first write of the first unit after its own checks, so the first unit holds its locks and
/// has not committed. The test starts the second unit once <see cref="Holding" /> completes.
/// </remarks>
internal sealed class ScimCommandHold : DbCommandInterceptor
{
    private readonly ScimDecisionGate _gate;
    private readonly Func<string, bool> _held;
    private readonly TaskCompletionSource _holding = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool _lockingReads;
    private volatile bool _started;
    private int _taken;

    /// <param name="held">Recognizes the command of the first unit to hold.</param>
    /// <param name="gate">The gate that reports the decision of the second unit.</param>
    /// <param name="lockingReads">Whether the engine protects decisions with locking reads.</param>
    public ScimCommandHold(
        Func<string, bool> held,
        ScimDecisionGate gate,
        bool lockingReads
    )
    {
        _held = held;
        _gate = gate;
        _lockingReads = lockingReads;
    }

    /// <summary>Gets a task that completes when the first unit is held.</summary>
    internal Task Holding => _holding.Task;

    /// <summary>Starts watching for the held command; commands of the arrangement before this call pass.</summary>
    internal void Start() => _started = true;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        await HoldAsync(command, cancellationToken);

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        await HoldAsync(command, cancellationToken);

        return result;
    }

    private async Task HoldAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        if (!_started
            || !_held(command.CommandText)
            || Interlocked.Exchange(ref _taken, 1) != 0)
        {
            return;
        }

        _gate.Arm(_lockingReads);
        _holding.TrySetResult();
        await _gate.Reached.WaitAsync(cancellationToken);
    }
}
