namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The group-specific portion of a provisioned resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimGroup
{
    /// <summary>Scoped internal link to the resource.</summary>
    public required string StorageKey { get; init; }
}
