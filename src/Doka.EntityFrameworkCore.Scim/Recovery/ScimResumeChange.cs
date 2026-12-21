namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Immutable administrative transition without a copy of the user's profile or credentials.</summary>
[PublicAPI]
public sealed record ScimResumeChange(
    string ReasonCode,
    string Actor,
    DateTimeOffset ChangedAt,
    long Revision,
    ScimResumeState State,
    string? Blocker,
    ScimResumeResult? Receipt
);
