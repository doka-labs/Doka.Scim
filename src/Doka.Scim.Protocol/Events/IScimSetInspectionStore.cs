namespace Doka.Scim.Protocol.Events;

/// <summary>Reads the delivery and retention state of stored events for operators.</summary>
/// <remarks>
///     The results carry no event content. The host authorizes the operator before it calls the store. Each result is a
///     snapshot; concurrent deliveries can change the state while the store reads it.
/// </remarks>
[PublicAPI]
public interface IScimSetInspectionStore
{
    /// <summary>Counts the open events of one outgoing feed.</summary>
    /// <param name="feed">The outgoing feed.</param>
    /// <param name="serialized">Whether the feed delivers its events one after the other.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ScimSetBacklog> ReadBacklogAsync(
        ScimSetFeed feed,
        bool serialized,
        CancellationToken cancellationToken
    );

    /// <summary>Lists open events of one outgoing feed that cannot be delivered now, in feed order.</summary>
    /// <remarks>An event gets its position with the first push or poll after its publication.</remarks>
    /// <param name="feed">The outgoing feed.</param>
    /// <param name="serialized">Whether the feed delivers its events one after the other.</param>
    /// <param name="maximum">The largest number of events to return.</param>
    /// <param name="after">The position the listing continues after, or null for its start.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<ScimSetHeldEvent>> ListHeldAsync(
        ScimSetFeed feed,
        bool serialized,
        int maximum,
        long? after,
        CancellationToken cancellationToken
    );

    /// <summary>Counts the push slots of the installation and receiver group of one policy.</summary>
    /// <param name="policy">The effective policy, including its previous installations and receiver groups.</param>
    /// <param name="feeds">The feeds of the receiver group whose waiting events are counted.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ScimPushCapacity> ReadCapacityAsync(
        ScimPushPolicy policy,
        IReadOnlyCollection<ScimSetFeed> feeds,
        CancellationToken cancellationToken
    );

    /// <summary>Counts the stored event data that is due for removal.</summary>
    /// <param name="feed">The feed to count, in both directions, or null for every feed of the store.</param>
    /// <param name="options">The effective lifetimes, which the cleanup uses.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ScimSetRetentionStatus> ReadRetentionAsync(
        ScimSetFeed? feed,
        ScimSetTransportOptions options,
        CancellationToken cancellationToken
    );
}
