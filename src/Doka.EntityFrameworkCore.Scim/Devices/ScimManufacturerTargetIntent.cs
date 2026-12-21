namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Exact resource change and registered service mapping for a manufacturer-identifier-dependent
/// effect.</summary>
[PublicAPI]
public sealed record ScimManufacturerTargetIntent(
    string Tenant,
    string Source,
    string ResourceId,
    long Revision,
    bool Deleted,
    string Service,
    string Target,
    string Mapping,
    long Generation
);
