namespace Doka.Scim.Protocol.Admission;

/// <summary>Coordinates capacity across all scopes sharing a provider installation.</summary>
[PublicAPI]
public interface IScimAdmissionCoordinator
{
    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider enters for every request, and the local coordinator completes synchronously whenever a permit is
    // free.
    /// <summary>Reserves capacity until the actual owner completes and disposes its permit.</summary>
    /// <param name="use">What the permit covers. It labels the permit for diagnosis and never changes its cost.</param>
    /// <param name="cancellationToken">Ends the wait for capacity.</param>
    ValueTask<IScimAdmissionLease> EnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    );

    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider enters for every request, and the local coordinator completes synchronously whenever a permit is
    // free.
    /// <summary>Attempts to cover additional independent work without queueing or displacing another caller.</summary>
    /// <param name="use">What the permit covers. It labels the permit for diagnosis and never changes its cost.</param>
    /// <param name="cancellationToken">Ends the attempt.</param>
    ValueTask<IScimAdmissionLease?> TryEnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    );
}
