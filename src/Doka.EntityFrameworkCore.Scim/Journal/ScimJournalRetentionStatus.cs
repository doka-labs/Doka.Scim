namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Current policy, outstanding expired entries and aggregate evidence of actual removals for one inventory.
/// </summary>
[PublicAPI]
public sealed record ScimJournalRetentionStatus(
    TimeSpan Retention,
    long ExpiredEntries,
    DateTimeOffset? LastRemoval,
    long ExpiredRemoved,
    long PrivacyRemoved
);
