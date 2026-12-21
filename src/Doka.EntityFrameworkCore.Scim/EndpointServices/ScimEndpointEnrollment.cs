namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Current trust and service capabilities explicitly released for one endpoint enrollment by the
/// host.</summary>
[PublicAPI]
public sealed record ScimEndpointEnrollment(
    string Tenant,
    string Source,
    string EndpointApp,
    string ApplicationType,
    string Service,
    string PolicyRevision,
    IReadOnlyList<string> AuthorizedAnchorSha256,
    bool HasOutOfBandAnchors,
    bool Dual = false,
    bool ExternalWithoutCertificate = false
);
