namespace Doka.Scim.Protocol.Accounts;

/// <summary>Authorized local inspection of a source link and its application status decisions.</summary>
[PublicAPI]
public sealed record ScimAccountLinkState(
    long Revision,
    bool Detached,
    bool Deleted,
    bool ContributionsPaused,
    bool? SourceActive,
    ScimAccountIdentity? Account,
    long? TargetRevision,
    bool? DesiredActive,
    bool? LocalStatusOverride,
    DateTimeOffset? OverrideExpires,
    long Generation
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountLinkState);
}
