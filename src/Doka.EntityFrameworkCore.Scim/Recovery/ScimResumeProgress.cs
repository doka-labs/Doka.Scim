namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Durable, scoped progress and last accepted adapter receipt for one named administrative decision.</summary>
[PublicAPI]
public sealed record ScimResumeProgress(
    ScimResumeTarget Target,
    ScimResumeState State,
    long Revision,
    string? Blocker,
    ScimResumeResult? Receipt,
    string Actor,
    DateTimeOffset ChangedAt
);
