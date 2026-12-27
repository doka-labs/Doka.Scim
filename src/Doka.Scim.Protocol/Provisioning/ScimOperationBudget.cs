namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Tracks the single monotonic processing window of an operation through completion and cleanup.</summary>
[PublicAPI]
public sealed class ScimOperationBudget : IDisposable
{
    private readonly CancellationToken _caller;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _combined;
    private readonly CancellationTokenSource _deadline;
    private readonly Lock _gate = new();
    private readonly TimeSpan _maximum;
    private TimeSpan _consumed;
    private ScimOperationContext? _context;
    private bool _disposed;
    private long _resumed;
    private int _suspensions;

    private ScimOperationBudget(
        IServiceProvider services,
        bool writing,
        CancellationToken callerCancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        callerCancellationToken.ThrowIfCancellationRequested();
        _caller = callerCancellationToken;
        _clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var options = services.GetService<ScimOperationBudgetOptions>() ?? new ScimOperationBudgetOptions();
        _maximum = writing
            ? options.Write
            : options.Read;

        if (_maximum <= TimeSpan.Zero
            || _maximum.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw new InvalidOperationException(
                "The configured SCIM operation budget is outside the supported timer range.");
        }

        _resumed = _clock.GetTimestamp();
        _deadline = new CancellationTokenSource(_maximum, _clock);
        _combined = CancellationTokenSource.CreateLinkedTokenSource(_deadline.Token, callerCancellationToken);
    }

    /// <summary>Gets the cancellation token for every database call and mapping in this attempt.</summary>
    public CancellationToken Token => _combined.Token;

    private bool Expired
    {
        get
        {
            lock (_gate)
            {
                return Consumed() >= _maximum || _deadline.IsCancellationRequested;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        if (_context is not null
            && ReferenceEquals(_context.Get<ScimOperationBudget>(), this))
        {
            _context.Set<ScimOperationBudget>(null);
        }

        _combined.Dispose();
        _deadline.Dispose();
    }

    /// <summary>Begins the single budget of an operation before its first authorization.</summary>
    internal static ScimOperationBudget Enter(
        ScimOperationContext context,
        bool writing,
        CancellationToken cancellationToken
    )
    {
        var budget = new ScimOperationBudget(context.Services, writing, cancellationToken) { _context = context };
        context.Set(budget);

        return budget;
    }

    /// <summary>Gets the longest time a write of these services can run.</summary>
    internal static TimeSpan WriteWindow(
        IServiceProvider services
    ) => (services.GetService<ScimOperationBudgetOptions>() ?? new ScimOperationBudgetOptions()).Write;

    /// <summary>Begins the budget of one write that does not span a whole request, such as a Bulk operation.</summary>
    internal static ScimOperationBudget StartWrite(
        IServiceProvider services,
        CancellationToken cancellationToken
    ) => new(services, true, cancellationToken);

    /// <summary>Stops the budget of the operation while it receives its body or waits for admission.</summary>
    internal static IDisposable? Suspend(
        ScimOperationContext context
    ) => context
        .Get<ScimOperationBudget>()
        ?.Suspend();

    /// <summary>Ends the measured part of the operation once its result is complete.</summary>
    internal static void Complete(
        ScimOperationContext context
    ) => context
        .Get<ScimOperationBudget>()
        ?.Halt();

    /// <summary>Runs a read under the budget of the operation, or under its own budget outside of one.</summary>
    internal static Task<T> ReadAsync<T>(
        ScimOperationContext context,
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken
    ) => context.Get<ScimOperationBudget>() is { } entered
        ? entered.ReadAsync(action)
        : ReadAsync(context.Services, action, cancellationToken);

    /// <summary>Runs a write under the budget of the operation, or under its own budget outside of one.</summary>
    internal static Task<T> WriteAsync<T>(
        ScimOperationContext context,
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken
    ) => context.Get<ScimOperationBudget>() is { } entered
        ? entered.WriteAsync(action)
        : WriteAsync(context.Services, action, cancellationToken);

    private TimeSpan Consumed() => _suspensions > 0
        ? _consumed
        : _consumed + _clock.GetElapsedTime(_resumed);

    private Suspension Suspend()
    {
        Halt();
        return new Suspension(this);
    }

    private void Halt()
    {
        lock (_gate)
        {
            if (!_disposed
                && _suspensions++ == 0)
            {
                _consumed += _clock.GetElapsedTime(_resumed);
                _deadline.CancelAfter(System.Threading.Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void Resume()
    {
        lock (_gate)
        {
            if (_disposed || --_suspensions > 0)
            {
                return;
            }

            _resumed = _clock.GetTimestamp();
            var remaining = _maximum - _consumed;
            if (remaining > TimeSpan.Zero)
            {
                _deadline.CancelAfter(remaining);
            }
            else
            {
                _deadline.Cancel();
            }
        }
    }

    /// <summary>Begins a read or search budget after reception and admission.</summary>
    public static ScimOperationBudget StartRead(
        IServiceProvider services,
        CancellationToken cancellationToken
    ) => new(services, false, cancellationToken);

    /// <summary>Checks that the authorized read result completed inside its original processing window.</summary>
    public void CheckReadCompleted()
    {
        _caller.ThrowIfCancellationRequested();
        if (Expired)
        {
            throw Timeout();
        }
    }

    /// <summary>
    ///     Maps a cancellation that the exhausted budget caused, and returns every other failure unchanged.
    /// </summary>
    /// <remarks>
    ///     A database error after the exhaustion counts as such a cancellation, also behind a wrapping exception:
    ///     SqlClient reports a command that its token cancelled as a database error. A failed commit takes no token
    ///     and may be stored, so it keeps its error.
    /// </remarks>
    public Exception GetTimeout(
        Exception error
    )
    {
        ArgumentNullException.ThrowIfNull(error);

        return IsTimeout(error)
            ? Timeout()
            : error;
    }

    /// <summary>Gets whether the exhausted budget, and not the caller, ended the work with this failure.</summary>
    internal bool IsTimeout(
        Exception error
    ) => !_caller.IsCancellationRequested
        && Expired
        && (error is OperationCanceledException
            || (ScimDatabaseFailure.IsCause(error) && !ScimDatabaseFailure.IsUnconfirmedCommit(error)));

    /// <summary>Runs and verifies one complete authorized read or search.</summary>
    public static async Task<T> ReadAsync<T>(
        IServiceProvider services,
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(services);
        using var budget = StartRead(services, cancellationToken);

        return await budget
            .ReadAsync(action)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Signals expiry but awaits real completion. A confirmed commit remains authoritative even if cleanup
    ///     outlasted the deadline.
    /// </summary>
    public static async Task<T> WriteAsync<T>(
        IServiceProvider services,
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(services);
        using var budget = StartWrite(services, cancellationToken);

        return await budget
            .WriteAsync(action)
            .ConfigureAwait(false);
    }

    internal async Task<T> ReadAsync<T>(
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<T>> action
    )
    {
        ThrowIfExhausted();
        try
        {
            var value = await action(Token)
                .ConfigureAwait(false);

            CheckReadCompleted();

            return value;
        }
        catch (Exception error) when (IsTimeout(error))
        {
            throw Timeout();
        }
    }

    internal async Task<T> WriteAsync<T>(
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<T>> action
    )
    {
        ThrowIfExhausted();
        try
        {
            return await action(Token)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (IsTimeout(error))
        {
            throw Timeout();
        }
    }

    // WHY: Authorization and validation ahead of the work already consume the budget of a request.
    private void ThrowIfExhausted()
    {
        _caller.ThrowIfCancellationRequested();
        if (Expired)
        {
            throw Timeout();
        }
    }

    internal static ScimProtocolException Timeout() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The configured SCIM operation time was exhausted.");

    private sealed class Suspension : IDisposable
    {
        private ScimOperationBudget? _budget;

        internal Suspension(
            ScimOperationBudget budget
        )
        {
            _budget = budget;
        }

        public void Dispose() => Interlocked
            .Exchange(ref _budget, null)
            ?.Resume();
    }
}
