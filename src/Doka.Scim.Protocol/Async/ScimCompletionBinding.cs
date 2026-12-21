namespace Doka.Scim.Protocol.Async;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimCompletionBinding(
    int Version,
    ScimCompletionFeed? Feed
)
{
    public string? CredentialRevision { get; init; }
    public string? CredentialChannel { get; init; }

    internal static ScimCompletionBinding For(
        ScimAsyncGrant grant,
        bool credentials = false
    ) => new(
        1,
        grant.CompletionFeed is { } feed
            ? new ScimCompletionFeed(
                feed.Scope.TenantId,
                feed.Scope.SourceId,
                feed.Scope.ActorId,
                feed.FeedId,
                feed.Incarnation,
                feed.Issuer,
                feed.Audience,
                feed.ReceiverId,
                feed.DisclosureRevision)
            : null)
    {
        CredentialRevision = credentials
            ? grant.Credentials?.Revision
            : null,
        CredentialChannel = credentials && ScimCompletionCredentialPolicy.Available(grant)
            ? grant.Encryption?.RecipientBinding ?? "confidential-result"
            : null,
    };
}
