namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Verified target incarnation, effective existence and applied SCIM revision for an application
/// projection.</summary>
[PublicAPI]
public sealed record ScimTargetEvidence(
    Guid Incarnation,
    long? AppliedResourceRevision,
    bool Exists,
    ScimTargetResumeMarker? Management = null
);
