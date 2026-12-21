namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Resolves the authenticated subject of /Me within its trusted tenant and provisioning source.</summary>
[PublicAPI]
public interface IScimMeResolver
{
    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider resolves this on every request, and a resolver usually decides from the caller's claims without
    // waiting.
    /// <summary>Returns the uniquely authorized subject binding. Creation requires an explicit host grant.</summary>
    ValueTask<ScimMeBinding?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimProvisioningOperation operation,
        CancellationToken cancellationToken
    );
}
