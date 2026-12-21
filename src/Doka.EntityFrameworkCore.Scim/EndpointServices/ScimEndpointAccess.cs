namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted service, target device and operation selected by the control or telemetry service.</summary>
[PublicAPI]
public sealed record ScimEndpointAccess(
    string Tenant,
    string Service,
    string ApplicationType,
    string Device,
    string Permission
);
