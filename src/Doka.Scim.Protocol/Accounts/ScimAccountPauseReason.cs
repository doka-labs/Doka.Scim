namespace Doka.Scim.Protocol.Accounts;

/// <summary>Why the rights contributions of a source link count or stay paused.</summary>
[PublicAPI]
public enum ScimAccountPauseReason
{
    /// <summary>The contributions count.</summary>
    None = 0,

    /// <summary>The source supplies <c>active: false</c>.</summary>
    SourceInactive = 1,

    /// <summary>The source removed <c>active</c> after <c>active: false</c>, and the pause stays in effect.</summary>
    RetainedAfterRemoval = 2,

    /// <summary>The source supplies no <c>active</c>, and the policy does not include such a source.</summary>
    MissingStatus = 3,
}
