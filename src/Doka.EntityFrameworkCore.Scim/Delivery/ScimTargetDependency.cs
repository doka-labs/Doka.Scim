namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Required revision of another mapped resource in the same target, tenant and source.</summary>
[PublicAPI]
public sealed record ScimTargetDependency(
    string Mapping,
    string ResourceType,
    string ResourceId,
    long MinimumRevision = 1,
    bool RequireLive = true
);
