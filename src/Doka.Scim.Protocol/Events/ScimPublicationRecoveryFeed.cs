namespace Doka.Scim.Protocol.Events;

/// <summary>A trusted feed and caller selected for processing historical contract corrections.</summary>
[PublicAPI]
public sealed record ScimPublicationRecoveryFeed(
    ClaimsPrincipal Caller,
    string FeedId
);
