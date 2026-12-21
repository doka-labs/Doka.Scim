namespace Doka.Scim.Protocol.Search;

/// <summary>Charges the temporal search budgets of one request.</summary>
/// <remarks>
///     WHY: A host may keep one limiter per application lifetime; the search core reaches it only through this
///     contract, so the core does not depend on the host lifetime.
/// </remarks>
internal interface IScimSearchRateLimiter
{
    /// <summary>Charges the given cost against the budgets the request selects.</summary>
    ValueTask<IScimSearchRateLease> AcquireAsync(
        ScimSearchRateRequest request,
        int cost,
        CancellationToken cancellationToken
    );
}
