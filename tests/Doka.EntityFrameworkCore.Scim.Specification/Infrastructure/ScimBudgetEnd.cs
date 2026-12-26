namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Where the processing time of a store unit ends.</summary>
public enum ScimBudgetEndPoint
{
    /// <summary>The matching command starts and the provider reports a cancellation.</summary>
    Command,

    /// <summary>The matching command starts and the provider reports a database failure, as SqlClient does.</summary>
    CommandReportedAsFailure,

    /// <summary>The matching command starts again after its first attempt failed with a transient error.</summary>
    RepeatedCommand,

    /// <summary>The commit starts.</summary>
    Commit,

    /// <summary>The commit is stored, but its confirmation is lost.</summary>
    UnconfirmedCommit,
}

/// <summary>Ends the processing time once, at the chosen point of a store unit.</summary>
internal sealed class ScimBudgetEnd : DbCommandInterceptor, IDbTransactionInterceptor
{
    private readonly ScimBudgetClock _clock;
    private readonly Func<string, bool> _matches;
    private readonly ScimBudgetEndPoint _point;

    public ScimBudgetEnd(
        ScimBudgetClock clock,
        ScimBudgetEndPoint point,
        Func<string, bool> matches
    )
    {
        _clock = clock;
        _point = point;
        _matches = matches;
    }

    /// <summary>Gets or sets whether the point is watched; off until the arrangement is complete.</summary>
    internal bool Armed { get; set; }

    /// <summary>Gets the number of matching commands that started.</summary>
    internal int Commands { get; private set; }

    public ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    )
    {
        if (Armed && _point == ScimBudgetEndPoint.Commit)
        {
            _clock.End();
        }

        return ValueTask.FromResult(result);
    }

    public Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        if (Armed && _point == ScimBudgetEndPoint.UnconfirmedCommit)
        {
            _clock.End();

            throw new ScimCanceledCommand();
        }

        return Task.CompletedTask;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Reach(command);

        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Reach(command);

        return ValueTask.FromResult(result);
    }

    private void Reach(
        DbCommand command
    )
    {
        if (!Armed
            || _point is ScimBudgetEndPoint.Commit or ScimBudgetEndPoint.UnconfirmedCommit
            || !_matches(command.CommandText))
        {
            return;
        }

        Commands++;
        if (_point == ScimBudgetEndPoint.RepeatedCommand
            && Commands == 1)
        {
            throw new ScimTransientFailure();
        }

        _clock.End();
        if (_point == ScimBudgetEndPoint.CommandReportedAsFailure)
        {
            throw new ScimCanceledCommand();
        }
    }
}
