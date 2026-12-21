namespace Doka.Scim.Protocol.Search;

/// <summary>The result of one charge of the temporal search budgets.</summary>
internal interface IScimSearchRateLease : IDisposable
{
    /// <summary>Gets whether the budgets admitted the request.</summary>
    bool IsAcquired { get; }

    /// <summary>Gets the attempt that charged the budgets, or null when a gateway admitted the request.</summary>
    ScimSearchRateAttempt? Attempt { get; }
}
