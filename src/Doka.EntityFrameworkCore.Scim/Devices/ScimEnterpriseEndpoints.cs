namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Server-assigned control and optional telemetry service URLs in their original SCIM spelling.</summary>
[PublicAPI]
public sealed record ScimEnterpriseEndpoints(
    string Control,
    string? Telemetry = null
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimEnterpriseEndpoints);
}
