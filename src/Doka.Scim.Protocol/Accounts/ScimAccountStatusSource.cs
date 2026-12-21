namespace Doka.Scim.Protocol.Accounts;

/// <summary>One eligible source of status for an account.</summary>
[PublicAPI]
public sealed record ScimAccountStatusSource(
    string Source,
    string UserId,
    bool? Active
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountStatusSource);
}
