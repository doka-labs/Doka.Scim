namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The reachable relationship before and after the operation. Null denotes an unreachable group.</summary>
[PublicAPI]
public sealed record ScimMembershipReachabilityChange(
    ScimMembershipPair Membership,
    bool? WasDirect,
    bool? IsDirect
);
