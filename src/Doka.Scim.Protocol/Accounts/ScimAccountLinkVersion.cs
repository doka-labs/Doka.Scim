namespace Doka.Scim.Protocol.Accounts;

/// <summary>Opaque link identity and revision used when fencing account delivery.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimAccountLinkVersion(
    string LinkId,
    long Revision,
    bool Bound
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountLinkVersion);
}
