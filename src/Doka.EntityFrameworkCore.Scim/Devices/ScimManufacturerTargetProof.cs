namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted host proof of one current authorized service binding for the precise change. A host aggregation
/// policy must resolve to one documented decision.</summary>
[PublicAPI]
public sealed record ScimManufacturerTargetProof(
    ScimManufacturerTargetIntent Intent,
    Guid Binding,
    long BindingRevision,
    Guid AuthorizationEvidence
);
