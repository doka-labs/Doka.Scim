namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authorized resource relationship in the inventory scan; attribute values are excluded.</summary>
[PublicAPI]
public sealed record ScimEntraConflictResource(
    ScimEntraConflict Rule,
    string ResourceId
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimEntraConflictResource);
}
