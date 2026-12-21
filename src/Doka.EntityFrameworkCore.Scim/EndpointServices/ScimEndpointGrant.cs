namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Installed credentials and explicitly authorized rights for the requested device, source, application and
///     service.
/// </summary>
[PublicAPI]
public sealed record ScimEndpointGrant(
    ScimEndpointBindingId Binding,
    ScimEndpointAuthentication Mode,
    ScimEndpointCertificate? Certificate,
    IReadOnlyList<string> AuthorizedPermissions
);
