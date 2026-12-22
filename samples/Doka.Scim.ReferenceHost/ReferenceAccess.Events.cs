namespace Doka.Scim.ReferenceHost;

// WHY: The host registers these contracts only when Scim:SecurityEvents names a feed. Each feed serves the
// channel of one configured client and pushes notices of that inventory's changes to the feed's receiver.
internal sealed partial class ReferenceAccess : IScimPublicationSubscriptions, IScimSetFeedAuthority,
    IScimPushFeedDirectory
{
    private const string FeedIncarnation = "1";

    // WHY: Only the host's own push worker publishes and transmits. A token of a provisioning client never
    // carries this principal, so the push and poll routes stay closed to every HTTP caller.
    private readonly ClaimsPrincipal _publisher = new(new ClaimsIdentity("reference-host-events"));

    public Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
        ScimPublicationChange change,
        CancellationToken cancellationToken
    ) => Task.FromResult<IReadOnlyList<ScimPublicationTarget>>(
        (_events?.Feeds ?? [])
        .Select(feed => (Feed: feed, Grant: Grant(feed)))
        .Where(pair => pair.Grant.Feed.Scope.TenantId == change.Scope.TenantId
            && pair.Grant.Feed.Scope.SourceId == change.Scope.SourceId)
        .Select(pair => new ScimPublicationTarget(
            pair.Grant,
            pair.Feed.Id + "." + pair.Grant.Feed.DisclosureRevision,
            static _ => true,
            static (_, _) => true,
            static _ => true))
        .ToArray());

    public Task<IReadOnlyList<ScimPublicationRecoveryFeed>> ActiveAsync(
        CancellationToken cancellationToken
    ) => Task.FromResult<IReadOnlyList<ScimPublicationRecoveryFeed>>(
        (_events?.Feeds ?? [])
        .Select(feed => new ScimPublicationRecoveryFeed(_publisher, feed.Id))
        .ToArray());

    public Task<ScimSetFeedGrant?> ResolveAsync(
        ClaimsPrincipal caller,
        string feedId,
        ScimSetFeedOperation operation,
        CancellationToken cancellationToken
    )
    {
        var feed = _events?.Feeds.FirstOrDefault(candidate => candidate.Id == feedId);
        if (feed is null
            || !ReferenceEquals(caller, _publisher)
            || operation is not (ScimSetFeedOperation.Publish
                or ScimSetFeedOperation.Transmit
                or ScimSetFeedOperation.Recover))
        {
            return Task.FromResult<ScimSetFeedGrant?>(null);
        }

        return Task.FromResult<ScimSetFeedGrant?>(Grant(feed));
    }

    /// <summary>
    ///     Returns the grant of a feed: the inventory and field grants of its client's channel, signed with the host
    ///     key and pushed with the feed's bearer token.
    /// </summary>
    private ScimSetFeedGrant Grant(
        ReferenceSecurityEvents.ReferenceFeed feed
    )
    {
        var events = _events ?? throw new InvalidOperationException("No security events are configured.");
        var client = _clients[feed.Client];
        var token = feed.Token;

        return new ScimSetFeedGrant(
            new ScimSetFeed(
                new ScimProvisioningScope(client.Tenant, client.Source, client.Subject),
                feed.Id,
                FeedIncarnation,
                _base.AbsoluteUri,
                feed.Audience,
                feed.Id) { DisclosureRevision = client.PolicyRevision },
            events.SigningKey,
            PublisherCredentials: new SigningCredentials(events.SigningKey, SecurityAlgorithms.EcdsaSha256),
            Peer: new ScimSetPeer(
                feed.Endpoint,
                (request, _) =>
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    return Task.CompletedTask;
                }));
    }

    // WHY: A client learns the event types of the feeds bound to its own channel; the anonymous view names what
    // the installation delivers at all.
    private IReadOnlyList<string>? EventUris(
        Client? client
    ) => _events is not null && (client is null || _events.Feeds.Any(feed => feed.Client == client.Subject))
        ? _events.EventUris
        : null;

    /// <summary>Registers the asynchronous authority and the feed contracts the configuration enables.</summary>
    internal void AddSecurityEvents(
        IServiceCollection services
    )
    {
        if (_events is null)
        {
            return;
        }

        if (_events.AsyncMode is { } mode)
        {
            services.AddSingleton(new ScimAsyncOptions { Mode = mode });
            services.AddSingleton<IScimAsyncAuthority>(this);
        }

        if (_events.Feeds.Count != 0)
        {
            services.AddSingleton<IScimPublicationSubscriptions>(this);
            services.AddSingleton<IScimSetFeedAuthority>(this);
            services.AddSingleton<IScimPushFeedDirectory>(this);
        }
    }
}
