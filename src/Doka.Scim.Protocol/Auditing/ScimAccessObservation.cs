namespace Doka.Scim.Protocol.Auditing;

/// <summary>Data-minimized description of one access that the provider served, sent or executed.</summary>
/// <param name="CorrelationId">The identity of the request, of the exchange, of the file run or of the call.</param>
/// <param name="ObservedAt">The time the access ended.</param>
/// <param name="Operation">The category of the operation, without a target or a filter.</param>
/// <param name="Outcome">What the provider observed at the end of the access.</param>
/// <param name="HttpStatus">
///     The status of the response that the provider prepared or that the peer sent, or null without a response.
/// </param>
/// <param name="Authenticated">Whether the caller carried an authenticated identity.</param>
/// <param name="Tenant">The trusted tenant, or null while it was not established.</param>
/// <param name="Source">The trusted source, or null while it was not established.</param>
/// <param name="Actor">The trusted actor, or null while it was not established.</param>
/// <param name="ResourceEffect">The confirmed effect of a write, or null.</param>
[PublicAPI]
public sealed record ScimAccessObservation(
    Guid CorrelationId,
    DateTimeOffset ObservedAt,
    string Operation,
    string Outcome,
    int? HttpStatus,
    bool Authenticated,
    string? Tenant,
    string? Source,
    string? Actor,
    string? ResourceEffect
)
{
    /// <summary>Gets where the provider observed the access.</summary>
    public ScimAccessOrigin Origin { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccessObservation);
}
