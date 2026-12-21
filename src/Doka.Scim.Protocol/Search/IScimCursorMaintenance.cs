namespace Doka.Scim.Protocol.Search;

/// <summary>Removes durable continuation state after its advertised expiration.</summary>
[PublicAPI]
public interface IScimCursorMaintenance
{
    /// <summary>Deletes expired references and reports the affected row count.</summary>
    Task<int> PurgeExpiredAsync(
        CancellationToken cancellationToken
    );
}
