namespace Doka.Scim.Protocol.Events;

/// <summary>Produces per-recipient authorized publications for the central write unit of work.</summary>
[PublicAPI]
public interface IScimPublicationPreparer
{
    /// <summary>
    ///     False when the preparer has nothing to publish on this host, such as when no subscriptions are
    ///     registered. The writer then skips the work publication needs.
    /// </summary>
    bool IsActive => true;

    /// <summary>Returns only authorized encrypted immutable originals or data-minimized blocked obligations.</summary>
    Task<IReadOnlyList<ScimPreparedPublication>> PrepareAsync(
        ScimPublicationChange change,
        ScimPublicationState state,
        CancellationToken cancellationToken
    );
}
