namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The user-specific portion of a provisioned resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class ScimUser
{
    /// <summary>Scoped internal link to the resource.</summary>
    public required string StorageKey { get; init; }

    /// <summary>Original user name supplied by the provisioning source.</summary>
    public required string UserName { get; init; }

    /// <summary>Prepared user name used for standards-based comparisons.</summary>
    public required string ComparisonKey { get; init; }

    /// <summary>Fixed-length uniqueness key for the prepared name within its inventory.</summary>
    public required string ScopedNameKey { get; init; }

    /// <summary>Optional administrative status reported by the source.</summary>
    public bool? Active { get; init; }
}
