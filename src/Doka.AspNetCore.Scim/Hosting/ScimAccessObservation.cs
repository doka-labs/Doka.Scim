namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Data-minimized description of a request at the provider's HTTP boundary.</summary>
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
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccessObservation);
}
