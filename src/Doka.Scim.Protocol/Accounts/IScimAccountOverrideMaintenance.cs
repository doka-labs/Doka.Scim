namespace Doka.Scim.Protocol.Accounts;

/// <summary>Re-applies accounts whose explicitly time-limited local status overrides have expired.</summary>
[PublicAPI]
public interface IScimAccountOverrideMaintenance
{
    /// <summary>
    ///     Revalidates and applies at most the specified number of expired overrides in separate account transactions.
    /// </summary>
    Task<int> ExpireDueAsync(
        int maximumAccounts,
        CancellationToken cancellationToken
    );
}
