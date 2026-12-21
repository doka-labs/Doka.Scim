namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Supplies active authenticated outbound feed bindings and their installation-specific transport instructions.
/// </summary>
[PublicAPI]
public interface IScimPushFeedDirectory
{
    /// <summary>
    ///     Enumerates active configured push subscriptions under trusted principals for this coordination cycle.
    /// </summary>
    Task<IReadOnlyList<ScimPublicationRecoveryFeed>> ActiveAsync(
        CancellationToken cancellationToken
    );
}
