namespace Doka.Scim.Protocol.Async;

/// <summary>Configuration for the RFC 9967 asynchronous request and dedicated result contract.</summary>
[PublicAPI]
public sealed class ScimAsyncOptions
{
    internal string DefaultModeName => Mode switch
    {
        ScimAsyncMode.Request => ScimAsyncRequestModes.Request,
        ScimAsyncMode.LongRunning => ScimAsyncRequestModes.Long,
        ScimAsyncMode.None => ScimAsyncRequestModes.None,
        _ => throw new InvalidOperationException("Unknown configured asynchronous request mode."),
    };

    /// <summary>
    ///     Accepts asynchronous requests once an <see cref="IScimAsyncAuthority" /> is registered. Set to false to
    ///     execute every new request synchronously and publish <c>none</c>; accepted operations still complete.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Selects the default asynchronous response mode for bindings with no explicit mode.</summary>
    public ScimAsyncMode Mode { get; init; } = ScimAsyncMode.Request;

    /// <summary>Automatic waiting interval in long mode, measured from request reception.</summary>
    public TimeSpan LongThreshold { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Waiting interval for an explicit asynchronous preference without wait.</summary>
    public TimeSpan WaitWithoutPreference { get; init; }

    /// <summary>
    ///     Maximum lifetime of a separately protected sensitive request body from its original acceptance.
    /// </summary>
    public TimeSpan SensitiveInputLifetime { get; init; } = TimeSpan.FromHours(24);

    /// <summary>
    ///     Time from the original acceptance in which the worker repeats an attempt that failed inside the provider.
    ///     Afterwards the failure of the next attempt becomes the result, and later parts of a Bulk request no longer
    ///     wait for a part without a grant.
    /// </summary>
    public TimeSpan RetryLifetime { get; init; } = TimeSpan.FromHours(24);

    /// <summary>
    ///     Window for the wait after the first attempt that ended without a result. Each further attempt doubles it up
    ///     to <see cref="MaximumRetryDelay" />. The worker waits a random part of the window, at least half of it.
    /// </summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Longest window for the wait between two attempts of the same operation.</summary>
    public TimeSpan MaximumRetryDelay { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Retention of data-minimized terminal operation evidence from its original completion.</summary>
    public TimeSpan HistoryLifetime { get; init; } = TimeSpan.FromDays(90);

    /// <summary>Retains completed results from their original UTC completion time.</summary>
    public TimeSpan ResultLifetime { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Maximum requested synchronous waiting time after durable acceptance.</summary>
    public TimeSpan MaximumWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Uses the permanent resource URI for initial acceptance when allowed.</summary>
    public bool UseResourceLocation { get; init; }

    /// <summary>Conceals the pending state using HTTP 404 rather than 202.</summary>
    public bool ConcealPending { get; init; }

    /// <summary>Conceals a permanently removed result using HTTP 404 rather than 410.</summary>
    public bool ConcealRemoved { get; init; }

    /// <summary>
    ///     Includes the authorized historical resource in a successful completion SET for an individual or Bulk
    ///     operation.
    /// </summary>
    public bool IncludeSuccessBody { get; init; } = true;

    /// <summary>Worker interval for pending work and bounded retention cleanup.</summary>
    public TimeSpan WorkerInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Rejects lifetimes, intervals and modes the worker and the result contract cannot honor.</summary>
    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(HistoryLifetime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ResultLifetime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(WorkerInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(SensitiveInputLifetime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RetryLifetime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RetryDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumRetryDelay, RetryDelay);

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaximumWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(LongThreshold, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(WaitWithoutPreference, TimeSpan.Zero);

        if (!Enum.IsDefined(Mode))
        {
            throw new ArgumentOutOfRangeException(nameof(Mode));
        }
    }

    /// <summary>Gets the window for the wait after the given attempt, counted from one.</summary>
    internal TimeSpan RetryWindow(
        int attempt
    )
    {
        var window = RetryDelay;
        for (var doubled = 1; doubled < attempt && window < MaximumRetryDelay; doubled++)
        {
            // WHY: The comparison with the rest up to the maximum keeps the doubling inside the range of the type. A
            // division of the maximum would round and let an odd one be exceeded.
            window = window > MaximumRetryDelay - window
                ? MaximumRetryDelay
                : window + window;
        }

        return window;
    }

    /// <summary>
    ///     Gets the wait after the given attempt, counted from one: between half of its window and the whole window.
    /// </summary>
    /// <param name="attempt">The number of the attempt that ended without a result.</param>
    /// <param name="jitter">A random value from 0 up to 1.</param>
    internal TimeSpan RetryWait(
        int attempt,
        double jitter
    )
    {
        // WHY: The division of ticks rounds down, so the fixed part holds the odd tick and is never shorter than half
        // of the window. A window has at least one tick, so the wait has one as well.
        var window = RetryWindow(attempt)
            .Ticks;

        var random = window / 2;

        // WHY: The product rounds to the precision of a double, which can exceed the random part of a very long window.
        return TimeSpan.FromTicks(window - random + Math.Min(random, (long)(random * jitter)));
    }

    internal ScimAsyncMode EffectiveMode(
        ScimServiceCapabilities? capabilities
    ) => capabilities?.AsyncRequest switch
    {
        ScimAsyncRequestModes.None => ScimAsyncMode.None,
        ScimAsyncRequestModes.Request => ScimAsyncMode.Request,
        ScimAsyncRequestModes.Long => ScimAsyncMode.LongRunning,
        _ => Mode,
    };
}
