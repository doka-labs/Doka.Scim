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
        try
        {
            var lease = await coordinator
                .EnterAsync(use, cancellationToken)
                .ConfigureAwait(false);

            return new Lease(lease, services);
        }
        catch (Exception error) when (IsCoordinationFailure(error))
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
        try
        {
            var lease = await coordinator
                .TryEnterAsync(use, cancellationToken)
                .ConfigureAwait(false);

            return lease is null
                ? null
                : new Lease(lease, services);
        }
        catch (Exception error) when (IsCoordinationFailure(error))
        {
            throw Unavailable(services, error);
        }
    }

    // WHY: Whatever kept the coordinator from answering, capacity is not proven, so no work may start. A
    // cancelled wait and the coordinator's own protocol answers, such as an occupied budget, keep their meaning.
    private static bool IsCoordinationFailure(
        Exception error
    ) => error is not OperationCanceledException and not ScimProtocolException;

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

        public Lease(
            IScimAdmissionLease inner,
            IServiceProvider services
        )
        {
            _inner = inner;
            _services = services;
        }

        public void Dispose() => DisposeAsync()
            .AsTask()
            .GetAwaiter()
            .GetResult();

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _inner
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // WHY: The operation under the permit already has its outcome; a failed return must not replace it.
                ReturnFailed(Logger(_services), error);
            }
        }
    }
}
