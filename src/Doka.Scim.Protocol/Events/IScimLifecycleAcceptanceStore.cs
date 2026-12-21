namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Atomically accepts an authorized committed effect and its first signed publication, returning its stable SET
///     identifier.
/// </summary>
[PublicAPI]
public interface IScimLifecycleAcceptanceStore
{
    /// <summary>
    ///     Recovers an existing acceptance for the exact authorized effect independently of current signing key
    ///     availability.
    /// </summary>
    Task<string?> FindAcceptedAsync(
        ScimSetFeed feed,
        ScimApplicationEffect effect,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Replays the original acceptance, including after SET cleanup, or commits the next effect in order.
    /// </summary>
    Task<string> AcceptAsync(
        ScimSetFeed feed,
        ScimApplicationEffect effect,
        ScimSetItem item,
        string contentDigest,
        CancellationToken cancellationToken
    );
}
