namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Authorized search page with an optional exact count and continuation.</summary>
[PublicAPI]
public sealed record ScimIdentityPage(
    IReadOnlyList<ScimStoredResource> Resources,
    long? TotalResults,
    ScimSearchPosition? Next,
    ScimSearchPosition? Previous = null,
    IReadOnlyList<ScimResourceSnapshot>? Snapshots = null,
    IReadOnlyList<ScimSearchPosition>? Positions = null,
    ScimSearchTotal? CountEvidence = null
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimIdentityPage);
}
