namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Identity of a device removal in the same journal transaction as the SCIM deletion.</summary>
[PublicAPI]
public sealed record ScimDeviceDeleteIntent(
    ScimDeviceDeleteTarget Target,
    string DeviceId,
    long Revision,
    string OperationId
);
