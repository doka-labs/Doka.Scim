namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Protects the stored tokens of a SET feed under the identity of the feed, its direction and the SET.
/// </summary>
internal static class ScimSetProtection
{
    internal static IDataProtector Protector(
        IDataProtectionProvider protection,
        ScimSetFeed feed,
        bool incoming,
        string id
    )
    {
        var scoped = protection.CreateProtector(
            "Doka.Scim.SET.v1",
            feed.Scope.TenantId,
            feed.Scope.SourceId,
            feed.FeedId,
            feed.Incarnation,
            feed.Issuer,
            feed.Audience,
            feed.ReceiverId,
            incoming
                ? "incoming"
                : "outgoing",
            id);

        return feed.DisclosureRevision is { } revision
            ? scoped.CreateProtector("disclosure", revision)
            : scoped;
    }
}
