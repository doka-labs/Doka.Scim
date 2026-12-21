namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Result of the resolver's current refresh, independently of any still valid or intentionally stale positive
///     cached record.
/// </summary>
[PublicAPI]
public enum ScimPtrResult
{
    /// <summary>A qualified, current, positive answer was obtained.</summary>
    Positive,

    /// <summary>Authoritative absence of the requested name.</summary>
    NameError,

    /// <summary>Qualified absence of the requested PTR records.</summary>
    NoData,

    /// <summary>Transient DNS failure, e.g. timeout or SERVFAIL.</summary>
    TemporaryFailure,

    /// <summary>Answer provenance or semantics are indeterminate.</summary>
    Indeterminate,
}
