namespace Doka.Scim.Protocol.Accounts;

/// <summary>Identifiable eligible contribution to an application right.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimAccountContribution(
    string Source,
    string UserId,
    string GroupId,
    string MappingId,
    string Right,
    long LinkRevision,
    long Generation,
    bool Direct
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountContribution);
}
