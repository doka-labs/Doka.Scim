namespace Doka.EntityFrameworkCore.Scim;

/// <summary>A group and subject in the source inventory of a membership operation.</summary>
[PublicAPI]
public sealed record ScimMembershipPair(
    string GroupId,
    string SubjectId,
    string SubjectType
);
