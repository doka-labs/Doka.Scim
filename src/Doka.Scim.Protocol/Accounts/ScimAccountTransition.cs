namespace Doka.Scim.Protocol.Accounts;

/// <summary>
///     Authorized generation transition for one target account. The estimate is recomputed under revision checking at
///     application.
/// </summary>
[PublicAPI]
public sealed record ScimAccountTransition(
    ScimAccountIdentity Account,
    long TargetRevision,
    long PriorGeneration,
    long ProposedGeneration,
    bool? ProposedStatus,
    bool SecurityLocked,
    bool OverridePresent,
    IReadOnlyList<string> AddedRights,
    IReadOnlyList<string> RemovedRights,
    IReadOnlyList<string> ProfileFields
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountTransition);
}
