namespace Doka.Scim.Protocol.Events;

/// <summary>Durable feed-specific receiver inbox and publisher delivery state.</summary>
[PublicAPI]
public interface IScimSetStore
{
    /// <summary>The default byte limit of one delivered page, 10 MiB.</summary>
    const int DefaultMaximumBytes = 10 * 1024 * 1024;

    /// <summary>
    ///     Durably stages a verified incoming token or an explicitly authorized outbound publication, idempotently.
    ///     Refuses an outgoing feed removal with 409 when the feed published a delete event for the same subject, in
    ///     the same transaction as the staging.
    /// </summary>
    Task StageAsync(
        ScimSetFeed feed,
        bool incoming,
        ScimSetItem item,
        string contentDigest,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Reads original unacknowledged tokens from the outbound binding and atomically marks attempted deliveries.
    /// </summary>
    Task<ScimSetPage> DeliverAsync(
        ScimSetFeed feed,
        int maximum,
        int maximumBytes,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Opens each candidate with the current authorized disclosure binding. A null result withholds that original.
    /// </summary>
    Task<ScimSetPollPage> PollAsync(
        ScimSetFeed feed,
        ScimSetPoll request,
        int maximum,
        int maximumBytes,
        Func<ScimSetItem, string?> open,
        CancellationToken cancellationToken
    );

    /// <summary>Records the first valid acknowledgment of an attempted delivery or its recipient error.</summary>
    Task ConfirmAsync(
        ScimSetFeed feed,
        ScimSetPoll poll,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Resumes a polled original that the receiver reported as an error, once a trusted repair returns its
    ///     evidence; the next poll hands it out again in its feed order.
    /// </summary>
    Task<bool> ResumeAsync(
        ScimSetFeed feed,
        string eventId,
        Func<ScimSetFeed, string, CancellationToken, Task<Guid?>> verify,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Opens an inbound or outbound token under its original binding, respecting its first-ack recovery deadline.
    /// </summary>
    Task<ScimSetItem?> RecoverAsync(
        ScimSetFeed feed,
        bool incoming,
        string id,
        TimeSpan recoveryWindow,
        CancellationToken cancellationToken
    );

    /// <summary>Lists original, ungenerated blocked obligations for one currently authorized recipient feed.</summary>
    Task<IReadOnlyList<ScimPublicationBlock>> BlocksAsync(
        ScimSetFeed feed,
        int maximum,
        ScimPublicationBlock? after,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Releases one explicitly corrected historical obligation exactly once, preserving its original correlation.
    /// </summary>
    Task<bool> ReleaseBlockAsync(
        ScimSetFeed feed,
        ScimPublicationBlock block,
        ScimPreparedPublication replacement,
        CancellationToken cancellationToken
    );

    /// <summary>Removes obsolete acknowledged original content. Pending or errored deliveries remain intact.</summary>
    Task<int> PurgeAsync(
        TimeSpan recoveryWindow,
        int maximum,
        CancellationToken cancellationToken
    );
}
