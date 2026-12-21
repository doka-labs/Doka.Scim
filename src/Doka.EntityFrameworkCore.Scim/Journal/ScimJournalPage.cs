namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Resource-specific history page. Use its last revision as the next exclusive lower bound.</summary>
[PublicAPI]
public sealed record ScimJournalPage(
    IReadOnlyList<ScimJournalRevision> Entries,
    bool HasMore
);
