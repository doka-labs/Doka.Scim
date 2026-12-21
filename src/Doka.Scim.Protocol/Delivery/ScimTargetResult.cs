namespace Doka.Scim.Protocol.Delivery;

/// <summary>Classified result with an optional trusted minimum waiting interval.</summary>
[PublicAPI]
public sealed record ScimTargetResult(
    ScimTargetOutcome Outcome,
    TimeSpan? RetryAfter = null
)
{
    /// <summary>Verified backend receipt identifier when required by the recipient contract.</summary>
    public Guid? EvidenceId { get; init; }
}
