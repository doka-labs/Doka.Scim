namespace Doka.Scim.Protocol.Accounts;

/// <summary>Stable host identity for an account incarnation, within the authorized tenant and target.</summary>
[PublicAPI]
public sealed record ScimAccountIdentity(
    string Key,
    string Incarnation
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountIdentity);
}
