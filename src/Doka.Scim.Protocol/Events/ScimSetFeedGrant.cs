namespace Doka.Scim.Protocol.Events;

/// <summary>Cryptographic parameters and current authorization for this feed incarnation.</summary>
[PublicAPI]
public sealed record ScimSetFeedGrant(
    ScimSetFeed Feed,
    SecurityKey VerificationKey,
    string SigningAlgorithm = SecurityAlgorithms.EcdsaSha256,
    ScimSetEncryption? Encryption = null,
    ScimSetEventPolicy? EventPolicy = null,
    SigningCredentials? PublisherCredentials = null,
    ScimSetPeer? Peer = null,
    ScimPushPolicy? PushPolicy = null
)
{
    /// <summary>Declares trusted receiver prerequisites for manually published verified SETs.</summary>
    public Func<JsonElement, ScimPushPrerequisites>? ResolvePrerequisites { get; init; }

    /// <summary>
    ///     Reads an immutable effect committed with the application transaction after checking current resource, link
    ///     and feed disclosure. A missing proof denies publication.
    /// </summary>
    public Func<string, CancellationToken, Task<ScimApplicationEffect?>>? ReadConfirmedEffect { get; init; }

    internal bool HasSameFeed(
        ScimSetFeedGrant other
    ) => Feed.FeedId == other.Feed.FeedId
        && Feed.Incarnation == other.Feed.Incarnation
        && Feed.Scope.TenantId == other.Feed.Scope.TenantId
        && Feed.Scope.SourceId == other.Feed.Scope.SourceId
        && Feed.ReceiverId == other.Feed.ReceiverId
        && Feed.Issuer == other.Feed.Issuer
        && Feed.Audience == other.Feed.Audience;

    internal bool HasSameDisclosure(
        ScimSetFeedGrant other
    ) => HasSameFeed(other) && Feed.DisclosureRevision == other.Feed.DisclosureRevision;

    /// <inheritdoc />
    public override string ToString() => nameof(ScimSetFeedGrant);
}
