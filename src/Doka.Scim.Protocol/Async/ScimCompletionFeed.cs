namespace Doka.Scim.Protocol.Async;

internal sealed record ScimCompletionFeed(
    string Tenant,
    string Source,
    string Actor,
    string FeedId,
    string Incarnation,
    string Issuer,
    string Audience,
    string Receiver,
    string? DisclosureRevision
);
