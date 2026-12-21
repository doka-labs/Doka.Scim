namespace Doka.Scim.Protocol.Delivery;

/// <summary>Versioned, scoped and stable recovery intent. Includes no raw resource values.</summary>
[PublicAPI]
public sealed record ScimRepairRequest(
    string RecoveryId,
    ScimTargetOperation First,
    ScimTargetOperation Last,
    string PolicyRevision,
    long CurrentGeneration,
    ScimRepairMethod Requested,
    string? IncidentId
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimRepairRequest);
}
