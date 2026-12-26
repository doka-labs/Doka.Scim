namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Moves the clock of an operation once its database work reaches a chosen step.</summary>
internal sealed class ScimBudgetStep
{
    private readonly ScimJumpClock _clock;
    private bool _atCommit;
    private TimeSpan _by;
    private Func<string, bool>? _command;
    private Func<Exception>? _failure;
    private bool _repeats;
    private int _skipped;

    public ScimBudgetStep(
        ScimJumpClock clock
    )
    {
        _clock = clock;
        Commands = new CommandStep(this);
        Transactions = new CommitStep(this);
    }

    internal IInterceptor Commands { get; }

    internal IInterceptor Transactions { get; }

    /// <summary>Gets how often the step was reached.</summary>
    internal int Reached { get; private set; }

    /// <summary>
    /// Moves the clock right before a matching command is sent; <paramref name="failure" /> then ends the command.
    /// </summary>
    /// <param name="command">Recognizes the command text.</param>
    /// <param name="by">How far the clock moves.</param>
    /// <param name="skip">How many matching commands pass first.</param>
    /// <param name="repeats">Whether every later matching command moves the clock again.</param>
    /// <param name="failure">The failure of the driver, or null to send the command.</param>
    internal void AtCommand(
        Func<string, bool> command,
        TimeSpan by,
        int skip = 0,
        bool repeats = false,
        Func<Exception>? failure = null
    )
    {
        _command = command;
        _by = by;
        _skipped = skip;
        _repeats = repeats;
        _failure = failure;
    }

    /// <summary>Moves the clock right before the next transaction commits.</summary>
    internal void AtCommit(
        TimeSpan by
    )
    {
        _atCommit = true;
        _by = by;
    }

    private void OnCommand(
        string text
    )
    {
        if (_command is not { } matches
            || !matches(text)
            || _skipped-- > 0)
        {
            return;
        }

        if (!_repeats)
        {
            _command = null;
        }

        Reached++;
        _clock.Jump(_by);
        if (_failure is { } failure)
        {
            throw failure();
        }
    }

    private void OnCommit()
    {
        if (_atCommit)
        {
            _atCommit = false;
            Reached++;
            _clock.Jump(_by);
        }
    }

    private sealed class CommandStep : DbCommandInterceptor
    {
        private readonly ScimBudgetStep _step;

        internal CommandStep(
            ScimBudgetStep step
        )
        {
            _step = step;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            _step.OnCommand(command.CommandText);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            _step.OnCommand(command.CommandText);

            return ValueTask.FromResult(result);
        }
    }

    private sealed class CommitStep : DbTransactionInterceptor
    {
        private readonly ScimBudgetStep _step;

        internal CommitStep(
            ScimBudgetStep step
        )
        {
            _step = step;
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            _step.OnCommit();

            return ValueTask.FromResult(result);
        }
    }
}
