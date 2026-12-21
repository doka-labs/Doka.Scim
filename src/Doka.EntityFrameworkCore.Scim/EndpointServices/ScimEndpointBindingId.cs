namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One installed and versioned service binding in one source inventory.</summary>
[PublicAPI]
public sealed record ScimEndpointBindingId(
    string Tenant,
    string Source,
    string Service,
    string ApplicationType,
    string EndpointApp,
    long ResourceRevision,
    string CredentialRevision
);
