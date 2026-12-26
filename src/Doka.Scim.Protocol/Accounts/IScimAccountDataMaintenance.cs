namespace Doka.Scim.Protocol.Accounts;

/// <summary>Removes account data whose retention period of the account policy has ended.</summary>
[PublicAPI]
public interface IScimAccountDataMaintenance
{
    /// <summary>
    ///     Removes at most the specified number of due rows. A policy without <see cref="ScimAccountRetention" />
    /// removes nothing.
    /// </summary>
    Task<int> PurgeDueAsync(
        int maximumRows,
        CancellationToken cancellationToken
    );
}
