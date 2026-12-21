namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Result of an authorized compatibility change, including the effective configuration revision.</summary>
[PublicAPI]
public sealed record ScimEntraChange(
    bool Accepted,
    long Revision,
    IReadOnlyList<ScimEntraConflictResource> Conflicts
);
