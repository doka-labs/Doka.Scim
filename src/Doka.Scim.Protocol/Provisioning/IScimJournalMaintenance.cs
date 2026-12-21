namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Runs a bounded retention pass against authoritative source-specific retention settings.</summary>
[PublicAPI]
public interface IScimJournalMaintenance
{
    /// <summary>
    ///     Deletes at most the requested number of expired journal entries and records aggregate removal evidence.
    /// </summary>
    Task<int> PurgeDueAsync(
        int maximumEntries,
        CancellationToken cancellationToken
    );
}
