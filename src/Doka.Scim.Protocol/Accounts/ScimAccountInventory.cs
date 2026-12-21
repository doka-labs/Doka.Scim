namespace Doka.Scim.Protocol.Accounts;

/// <summary>The inventory of one tenant and source whose users an account takeover searches.</summary>
/// <param name="Tenant">The tenant of the inventory.</param>
/// <param name="Source">The source of the inventory within the tenant.</param>
[PublicAPI]
public sealed record ScimAccountInventory(
    string Tenant,
    string Source
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountInventory);
}
