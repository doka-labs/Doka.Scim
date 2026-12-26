namespace Doka.Scim.Protocol.Auditing;

/// <summary>Names one access before it runs.</summary>
/// <param name="Origin">Where the provider observes the access.</param>
/// <param name="CorrelationId">The identity that ties the observation to its request, run or exchange.</param>
/// <param name="Operation">The category of the operation.</param>
/// <param name="Authenticated">Whether the caller carried an authenticated identity.</param>
/// <param name="AnsweredStatus">The status of the peer's response to a completed exchange, or null.</param>
internal sealed record ScimAccessCall(
    ScimAccessOrigin Origin,
    Guid CorrelationId,
    string Operation,
    bool Authenticated,
    int? AnsweredStatus = null
)
{
    /// <summary>Describes the end of the access for the consumer.</summary>
    internal ScimAccessObservation End(
        DateTimeOffset observedAt,
        string outcome,
        int? status,
        ScimAccessEvidence evidence
    ) => new(
        CorrelationId,
        observedAt,
        Operation,
        outcome,
        status,
        Authenticated,
        evidence.Tenant,
        evidence.Source,
        evidence.Actor,
        evidence.ResourceEffect) { Origin = Origin };
}
