namespace Doka.Scim.Protocol.Events;

/// <summary>Coordinates local processing and retention independently of peer receipt and redelivery.</summary>
[PublicAPI]
public interface IScimSetProcessingStore
{
    /// <summary>Lists unprocessed, authorized inbox identifiers without fetching their protected bodies.</summary>
    Task<IReadOnlyList<string>> PendingAsync(
        ScimSetFeed feed,
        int maximum,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Stages same-context local processing and the durable proof in one transaction at most once per token.
    /// </summary>
    Task<bool> ProcessAsync(
        ScimSetFeed feed,
        string id,
        Func<ScimSetItem, CancellationToken, Task<ScimSetProcessingProof>> process,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Records subsequent host proof that all recovery and authenticity needs for a processed original are
    ///     satisfied.
    /// </summary>
    Task<bool> ReleaseOriginalAsync(
        ScimSetFeed feed,
        string id,
        string processingRevision,
        string evidence,
        CancellationToken cancellationToken
    );

    /// <summary>Retrieves minimal current diagnostic data for the exact feed and token until history expiry.</summary>
    Task<ScimSetEvidence?> EvidenceAsync(
        ScimSetFeed feed,
        bool incoming,
        string id,
        TimeSpan history,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Removes proven-unnecessary receiver originals and expired, nonessential terminal metadata while retaining
    ///     replay protection.
    /// </summary>
    Task CleanAsync(
        TimeSpan receiverHold,
        TimeSpan history,
        int maximum,
        CancellationToken cancellationToken
    );
}
