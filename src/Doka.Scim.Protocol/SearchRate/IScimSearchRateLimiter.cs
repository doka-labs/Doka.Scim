namespace Doka.Scim.Protocol.Search;

/// <summary>Charges the temporal search budgets of one request.</summary>
/// <remarks>
///     WHY: A host may keep one limiter per application lifetime; the search core reaches it only through this
///     contract, so the core does not depend on the host lifetime.
/// </remarks>
internal interface IScimSearchRateLimiter
{
    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // Every charged search calls this. With the SQLite store, 998 of 1,098 counted calls completed synchronously. A
    // store behind a network suspends; its round trip outweighs the extra bytes.
    /// <summary>Charges the given cost against the budgets the request selects.</summary>
    ValueTask<IScimSearchRateLease> AcquireAsync(
        ScimSearchRateRequest request,
        int cost,
        CancellationToken cancellationToken
    );
}
