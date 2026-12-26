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

    /// <summary>
    ///     Optional cause of an outcome other than <see cref="ScimTargetOutcome.Confirmed" />, shown as the reason of
    ///     the delivery status. It is stored in clear text, so it carries no released value and no credential material.
    /// </summary>
    public string? Reason { get; init; }
}
