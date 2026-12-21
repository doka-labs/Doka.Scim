namespace Doka.Scim.Protocol.Accounts;

/// <summary>Application-side effects authorized for the provider-owned share of an account.</summary>
[PublicAPI]
public sealed record ScimAccountProjection(
    ScimAccountIdentity Account,
    string Target,
    long TargetRevision,
    long Generation,
    string OperationId,
    bool? DesiredActive,
    bool? EffectiveActive,
    IReadOnlyList<string> AddProviderRights,
    IReadOnlyList<string> RemoveProviderRights,
    IReadOnlyList<ScimAccountContribution> Contributions,
    bool SignalDeletionMarker,
    string Cause,
    int RemainingLinks,
    bool? AdministrativeActive,
    bool? LocalStatusOverride,
    DateTimeOffset? OverrideExpires,
    bool? HandoverStatus,
    DateTimeOffset Changed,
    IReadOnlyList<ScimAccountLinkVersion> LinkVersions,
    IReadOnlyList<ScimProfileFieldEffect> ProfileFields
)
{
    /// <summary>The source resource whose successful SCIM deletion triggers this projection, when applicable.</summary>
    public ScimAccountDeletionOrigin? DeletionOrigin { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountProjection);
}
