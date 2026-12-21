namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Describes a capability to host operators independently of authorization for individual requests.</summary>
/// <param name="Feature">Stable identifier for the capability under inspection.</param>
/// <param name="State">Configuration state in the inspected binding.</param>
/// <param name="Reason">Explanation suitable for host diagnostics without credentials or personal data.</param>
/// <param name="Remedy">Action the host can take when intervention is needed.</param>
[PublicAPI]
public sealed record ScimFeatureDiagnostic(
    string Feature,
    ScimFeatureState State,
    string Reason,
    string? Remedy
)
{
    internal InvalidOperationException ConfigurationError() => new(
        Remedy is null
            ? Reason
            : string.Concat(Reason, " ", Remedy))
    {
        Data = { [typeof(ScimFeatureDiagnostic)] = this },
    };
}
