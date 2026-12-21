namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Resolves an operation to one authorized tenant, source, resource and field policy.</summary>
[PublicAPI]
public interface IScimProvisioningAccessResolver
{
    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider resolves this on every request, and a resolver usually decides from the caller's claims without
    // waiting.
    /// <summary>
    ///     Authorizes the operation and object using trusted host identity. A null result conceals the object.
    /// </summary>
    ValueTask<ScimProvisioningAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimResourceTypeDefinition resourceType,
        ScimProvisioningOperation operation,
        string? resourceId,
        CancellationToken cancellationToken
    );
}
