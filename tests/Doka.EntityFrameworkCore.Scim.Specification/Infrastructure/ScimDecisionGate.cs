namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Reports when the second unit of a race reaches the point where it decides on rows the first unit can change: either
/// a locking command starts, where the unit waits for the first one, or an unlocked decision read has returned its
/// rows.
/// </summary>
/// <remarks>
/// A race test pauses the first unit, arms the gate, starts the second unit and resumes the first unit once
/// <see cref="Reached" /> completes. While the first unit is paused only the second one sends commands, even when it
/// runs behind an HTTP endpoint. With the lock in place the second unit waits behind the first one; without it, the
/// second unit has already read the state from before the first unit commits. Either way the order is fixed without a
/// clock. On an engine without locking reads the serializable isolation protects the decision instead, and the second
/// unit can block before it sends any command, for example while SQLite admits one writer; the gate then reports the
/// start.
/// </remarks>
internal sealed class ScimDecisionGate : DbCommandInterceptor
{
    private readonly Func<string, bool> _decisionRead;
    private readonly Func<string, bool> _lockingRead;
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _armed;

    /// <param name="lockingRead">Recognizes the locking command of the second unit, reported when it starts.</param>
    /// <param name="decisionRead">Recognizes the unlocked decision read, reported once it has returned.</param>
    public ScimDecisionGate(
        Func<string, bool> lockingRead,
        Func<string, bool> decisionRead
    )
    {
        _lockingRead = lockingRead;
        _decisionRead = decisionRead;
    }

    /// <summary>Creates a gate that only the test reports, for example after observing a lock wait.</summary>
    public ScimDecisionGate() : this(_ => false, _ => false) { }

    /// <summary>Gets a task that completes when the second unit reaches its decision.</summary>
    internal Task Reached => _reached.Task;

    /// <summary>Reports that the second unit has reached its decision.</summary>
    internal void Reach() => _reached.TrySetResult();

    /// <summary>Starts watching the commands of the second unit; call it while the first unit is paused.</summary>
    /// <param name="lockingReads">
    /// Whether the engine protects the decision with locking reads; otherwise the start already counts as reached.
    /// </param>
    internal void Arm(
        bool lockingReads
    )
    {
        _armed = true;
        if (!lockingReads)
        {
            _reached.TrySetResult();
        }
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        ReportLock(command);

        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        ReportLock(command);

        return ValueTask.FromResult(result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default
    )
    {
        if (_armed && _decisionRead(command.CommandText))
        {
            _reached.TrySetResult();
        }

        return ValueTask.FromResult(result);
    }

    private void ReportLock(
        DbCommand command
    )
    {
        if (_armed && _lockingRead(command.CommandText))
        {
            _reached.TrySetResult();
        }
    }

    /// <summary>Reports whether the engine of the test database protects decisions with locking reads.</summary>
    internal static bool HasLockingReads(
        ScimTestDatabase database
    ) => database.Engine is "mariadb" or "mysql";

    /// <summary>Reports whether one statement of the command is the given statement on the given table.</summary>
    /// <remarks>A batched save prefixes its statements, for example with SET AUTOCOMMIT on MySQL.</remarks>
    internal static bool IsStatement(
        string command,
        string statement,
        string table
    ) => command
        .Split(';')
        .Select(part => part.TrimStart())
        .Any(part => part.StartsWith(statement, StringComparison.OrdinalIgnoreCase)
            && part.Contains(table, StringComparison.Ordinal));

    /// <summary>Recognizes a shared or exclusive locking read of MariaDB and MySQL.</summary>
    internal static bool IsLockingRead(
        string command
    ) => command.Contains("LOCK IN SHARE MODE", StringComparison.OrdinalIgnoreCase)
        || command.Contains("FOR SHARE", StringComparison.OrdinalIgnoreCase)
        || command.Contains("FOR UPDATE", StringComparison.OrdinalIgnoreCase);
}
