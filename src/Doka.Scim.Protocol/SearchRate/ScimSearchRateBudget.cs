namespace Doka.Scim.Protocol.Search;

/// <summary>One independently configured budget. Window algorithms grant Capacity per Period.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimSearchRateBudget(
    int Capacity,
    int Replenishment,
    TimeSpan Period
)
{
    /// <summary>Calculation applied before acquisition.</summary>
    public ScimSearchRateAlgorithm Algorithm { get; init; }

    /// <summary>Initial credit for a genuinely new token bucket. Null means full.</summary>
    public int? InitialCredit { get; init; }

    /// <summary>Number of equal-duration segments in the sliding window.</summary>
    public int Segments { get; init; } = 4;

    internal void Validate()
    {
        if (Capacity <= 0
            || Replenishment <= 0
            || Period <= TimeSpan.Zero
            || !Enum.IsDefined(Algorithm)
            || InitialCredit is < 0
            || InitialCredit > Capacity
            || Segments <= 0
            || (Algorithm == ScimSearchRateAlgorithm.SlidingWindow
                && (Segments > 10000 || Period.Ticks % Segments != 0))
            || (InitialCredit is not null
                && Algorithm is ScimSearchRateAlgorithm.FixedWindow or ScimSearchRateAlgorithm.SlidingWindow))
        {
            throw new InvalidOperationException("The search rate budget settings are inconsistent.");
        }
    }
}
