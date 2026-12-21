namespace Doka.AspNetCore.Scim.Search;

internal sealed class ScimSearchAdmissionLease : RateLimitLease, IScimSearchRateLease
{
    public ScimSearchAdmissionLease(
        bool allowed,
        ScimSearchRateAttempt? attempt = null
    )
    {
        IsAcquired = allowed;
        Attempt = attempt;
    }

    public override IEnumerable<string> MetadataNames => [];

    public ScimSearchRateAttempt? Attempt { get; }
    public override bool IsAcquired { get; }

    public override bool TryGetMetadata(
        string metadataName,
        out object? metadata
    )
    {
        metadata = null;
        return false;
    }
}
