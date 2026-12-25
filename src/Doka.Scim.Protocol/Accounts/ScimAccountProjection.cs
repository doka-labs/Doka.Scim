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

    /// <summary>
    ///     The target revision that <see cref="AddProviderRights" /> and <see cref="RemoveProviderRights" /> build on.
    ///     Null for the first projection of the account.
    /// </summary>
    public long? PreviousRevision { get; init; }

    /// <summary>The rule that produced <see cref="DesiredActive" />.</summary>
    public ScimAccountStatusOrigin DesiredOrigin { get; init; }

    /// <summary>
    ///     The part of <see cref="RemoveProviderRights" /> that the policy hands to the ownership adapter of the host.
    /// </summary>
    public IReadOnlyList<string> TransferProviderRights { get; init; } = [];

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountProjection);
}
