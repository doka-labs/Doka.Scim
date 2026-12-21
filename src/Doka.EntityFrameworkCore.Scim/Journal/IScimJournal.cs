namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Host audit interface for inspecting and maintaining authorized resource history.</summary>
[PublicAPI]
public interface IScimJournal
{
    /// <summary>
    ///     Reads one resource's revisions in ascending order, optionally between inclusive start and exclusive end
    ///     times.
    /// </summary>
    Task<ScimJournalPage> ReadAsync(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        long afterRevision,
        int count,
        DateTimeOffset? from,
        DateTimeOffset? until,
        CancellationToken cancellationToken
    );

    /// <summary>Changes the effective positive retention period of all remaining entries in the inventory.</summary>
    Task SetRetentionAsync(
        ScimProvisioningScope scope,
        TimeSpan retention,
        CancellationToken cancellationToken
    );

    /// <summary>Gets the current backlog and last successful removal status.</summary>
    Task<ScimJournalRetentionStatus> GetRetentionAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Erases one bounded batch of a selected resource's history under a separate privacy permission.
    /// </summary>
    Task<int> EraseAsync(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        int maximumEntries,
        CancellationToken cancellationToken
    );
}
