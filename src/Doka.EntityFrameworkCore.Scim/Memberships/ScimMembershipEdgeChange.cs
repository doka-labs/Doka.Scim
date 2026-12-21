namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One direct edge introduced or withdrawn by this operation.</summary>
[PublicAPI]
public sealed record ScimMembershipEdgeChange(
    ScimMembershipPair Membership,
    bool Added
);
