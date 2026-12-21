namespace Doka.Scim.Protocol.Search;

/// <summary>Time and replenishment basis for one search request budget.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimSearchRateAlgorithm
{
    /// <summary>Continuously earned credit, capped at capacity.</summary>
    TokenBucket,

    /// <summary>Discrete replenishment at complete period boundaries.</summary>
    DiscreteTokenBucket,

    /// <summary>One non-overlapping quota window.</summary>
    FixedWindow,

    /// <summary>Quota over a rolling series of equal-sized time segments.</summary>
    SlidingWindow,
}
