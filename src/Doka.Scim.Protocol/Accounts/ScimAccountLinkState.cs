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
    /// <summary>Why the contributions of this link count or stay paused.</summary>
    public ScimAccountPauseReason PauseReason { get; init; }

    /// <summary>
    ///     The source resource revision that last changed <see cref="SourceActive" /> or <see cref="PauseReason" />.
    /// </summary>
    public long SourceRevision { get; init; }

    /// <summary>When this link last ended by a detach, a takeover or a deletion. Null for a live link.</summary>
    public DateTimeOffset? Ended { get; init; }

    /// <summary>The rule that produced <see cref="DesiredActive" />.</summary>
    public ScimAccountStatusOrigin DesiredOrigin { get; init; }

    /// <summary>The source resource revision behind <see cref="DesiredActive" />, when a source caused it.</summary>
    public long? DesiredSourceRevision { get; init; }

    /// <summary>The mapping generation whose rule produced <see cref="DesiredActive" />.</summary>
    public long? DesiredGeneration { get; init; }

    /// <summary>
    ///     Whether the host reports a local security lock now. Null when the link names no live account.
    /// </summary>
    public bool? SecurityLocked { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountLinkState);
}
