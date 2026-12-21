namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One qualified reverse lookup from the service's resolver, with original positive data's timing and
/// provenance.</summary>
[PublicAPI]
public sealed record ScimPtrEvidence(
    Guid Probe,
    IPAddress Peer,
    ScimEndpointBindingId Binding,
    string PolicyRevision,
    ScimPtrResult Result,
    IReadOnlyList<string> Names,
    DateTimeOffset ObtainedAt,
    DateTimeOffset OriginalExpiry,
    bool QualifiedOrigin
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimPtrEvidence);
}
