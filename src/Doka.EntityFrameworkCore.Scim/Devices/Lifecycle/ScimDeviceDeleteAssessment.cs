namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Historical decision for the exact SCIM deletion and target-side contribution incarnation. Evidence refers
/// to a host-owned proof.</summary>
[PublicAPI]
public sealed record ScimDeviceDeleteAssessment(
    ScimDeviceDeleteIntent Intent,
    ScimDeviceDeleteDisposition Disposition,
    Guid BindingId,
    long BindingRevision,
    Guid EvidenceId
);
