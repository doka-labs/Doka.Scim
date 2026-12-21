namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Immutable target-side obligation. The message and binding generation are both required to fence a late
/// repeat.</summary>
[PublicAPI]
public sealed record ScimDeviceWithdrawal(
    ScimTargetOperation Operation,
    string Service,
    Guid BindingId,
    long BindingRevision,
    Guid PolicyEvidence
)
{
    /// <summary>Gets the registered collection endpoint bound to this withdrawal at deletion.</summary>
    public string ResourceEndpoint { get; init; } = ScimDeviceResourceTypes.Device.Endpoint;

    /// <summary>Gets the Device base schema bound to this withdrawal.</summary>
    public string SchemaId { get; } = ScimDeviceSchemas.Device.Id;
}
