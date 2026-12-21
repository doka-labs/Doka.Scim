namespace Doka.Scim.Protocol.Discovery;

/// <summary>Authorizes the caller to one tenant and source before schema discovery.</summary>
[PublicAPI]
public interface IScimDiscoveryAccessResolver
{
    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider resolves this on every request, and a resolver usually decides from the caller's claims without
    // waiting.
    /// <summary>Returns the current authorized view, or null when the caller has no unambiguous grant.</summary>
    ValueTask<ScimDiscoveryAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimDiscoveryEndpoint endpoint,
        CancellationToken cancellationToken
    );
}
