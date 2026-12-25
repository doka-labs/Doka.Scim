namespace Doka.Scim.Protocol.Admission;

/// <summary>
///     Keeps a failing coordination store from starting work or from changing the answer of finished work.
/// </summary>
internal static partial class ScimAdmissionGuard
{
    [LoggerMessage(
        4018,
        LogLevel.Warning,
        "A SCIM admission permit could not be returned to its coordination store and stays "
        + "occupied until verified recovery.")]
    private static partial void ReturnFailed(
        ILogger logger,
        Exception error
    );

    [LoggerMessage(
        4019,
        LogLevel.Warning,
        "The SCIM admission coordinator failed while a permit was requested; the work was rejected before it started.")]
    private static partial void EntryFailed(
        ILogger logger,
        Exception error
    );

    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider enters for every request, and the local coordinator completes synchronously whenever a permit is
    // free.
    /// <summary>Reserves capacity for a request operation while its budget pauses.</summary>
    internal static async ValueTask<IScimAdmissionLease> EnterAsync(
        ScimOperationContext context,
        IScimAdmissionCoordinator coordinator,
        CancellationToken cancellationToken
    )
    {
        // WHY: Waiting for capacity is not processing, so it does not consume the operation budget of the request.
        using var waiting = ScimOperationBudget.Suspend(context);

        return await EnterAsync(context.Services, coordinator, ScimAdmissionUse.Request, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider enters for every request, and the local coordinator completes synchronously whenever a permit is
    // free.
    internal static async ValueTask<IScimAdmissionLease> EnterAsync(
        IServiceProvider services,
        IScimAdmissionCoordinator coordinator,
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var lease = await coordinator
                .EnterAsync(use, cancellationToken)
                .ConfigureAwait(false);

            ScimAdmissionTelemetry.Entered(use, started, ScimAdmissionTelemetry.Granted);

            return new Lease(lease, services, use);
        }
        catch (Exception error) when (Recorded(use, started, error, cancellationToken)
            && IsCoordinationFailure(error, cancellationToken))
        {
            throw Unavailable(services, error);
        }
    }

    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider enters for every request, and the local coordinator completes synchronously whenever a permit is
    // free.
    internal static async ValueTask<IScimAdmissionLease?> TryEnterAsync(
        IServiceProvider services,
        IScimAdmissionCoordinator coordinator,
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var lease = await coordinator
                .TryEnterAsync(use, cancellationToken)
                .ConfigureAwait(false);

            ScimAdmissionTelemetry.Entered(
                use,
                started,
                lease is null
                    ? ScimAdmissionTelemetry.Occupied
                    : ScimAdmissionTelemetry.Granted);

            return lease is null
                ? null
                : new Lease(lease, services, use);
        }
        catch (Exception error) when (Recorded(use, started, error, cancellationToken)
            && IsCoordinationFailure(error, cancellationToken))
        {
            throw Unavailable(services, error);
        }
    }

    /// <summary>
    ///     Records the outcome of an entry that failed; returns true, so the exception filter goes on deciding.
    /// </summary>
    private static bool Recorded(
        ScimAdmissionUse use,
        long started,
        Exception error,
        CancellationToken cancellationToken
    )
    {
        ScimAdmissionTelemetry.Entered(use, started, ScimAdmissionTelemetry.OutcomeOf(error, cancellationToken));

        return true;
    }

    // WHY: Whatever kept the coordinator from answering, capacity is not proven, so no work may start. That
    // includes its own timeout, which a client such as HttpClient reports as a cancellation. A wait the caller
    // cancelled and the coordinator's own protocol answers, such as an occupied budget, keep their meaning.
    private static bool IsCoordinationFailure(
        Exception error,
        CancellationToken cancellationToken
    ) => error is not ScimProtocolException
        && (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested);

    // WHY: Nothing has started when the permit cannot be obtained, so the caller may simply retry later.
    private static ScimProtocolException Unavailable(
        IServiceProvider services,
        Exception error
    )
    {
        EntryFailed(Logger(services), error);
        return new ScimProtocolException(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "The SCIM operation capacity could not be confirmed.");
    }

    private static ILogger Logger(
        IServiceProvider services
    ) => services
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger(typeof(ScimAdmissionGuard));

    private sealed class Lease : IScimAdmissionLease
    {
        private readonly IScimAdmissionLease _inner;
        private readonly IServiceProvider _services;
        private readonly long _started = Stopwatch.GetTimestamp();
        private readonly ScimAdmissionUse _use;
        private int _ended;

        public Lease(
            IScimAdmissionLease inner,
            IServiceProvider services,
            ScimAdmissionUse use
        )
        {
            _use = use;
            _inner = inner;
            _services = services;
        }

        public void Dispose() => DisposeAsync()
            .AsTask()
            .GetAwaiter()
            .GetResult();

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0)
            {
                ScimAdmissionTelemetry.Ended(_use, _started);
            }

            try
            {
                await _inner
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception error)
            {
                // WHY: The operation under the permit already has its outcome; a failed return must not replace it.
                ReturnFailed(Logger(_services), error);
                ScimAdmissionTelemetry.Unreturned(_use);
            }
        }
    }
}
