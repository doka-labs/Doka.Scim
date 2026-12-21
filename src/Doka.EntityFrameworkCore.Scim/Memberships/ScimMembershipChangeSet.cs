namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Explicit direct-edge and effective reachability changes correlated with the resource change journal.
/// </summary>
[PublicAPI]
public sealed record ScimMembershipChangeSet(
    string OperationId,
    IReadOnlyList<ScimMembershipEdgeChange> Direct,
    IReadOnlyList<ScimMembershipReachabilityChange> Derived
);
