namespace Doka.Scim.Protocol.Channels;

/// <summary>Checks the SET feed bindings against the configured channels at the start.</summary>
internal static class ScimChannelFeedRule
{
    /// <summary>
    ///     Maps each bound feed, keyed by the tenant of its channel and the feed id, to the channel id it serves, and
    ///     adds one message per feed whose channel is unknown or that two channels of one tenant claim.
    /// </summary>
    internal static Dictionary<(string TenantId, string FeedId), string> Bind(
        IReadOnlyList<(ScimChannel Channel, ScimChannelPolicy Policy)> channels,
        IEnumerable<(string FeedId, string ChannelId)> feeds,
        List<string> errors
    )
    {
        var tenants = channels
            .GroupBy(item => item.Channel.Id, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.First()
                        .Channel.TenantId
                    ?? ScimChannelRegistry.DefaultTenant,
                StringComparer.Ordinal);

        var bound = new Dictionary<(string TenantId, string FeedId), string>();
        foreach (var (feedId, channelId) in feeds)
        {
            if (!tenants.TryGetValue(channelId, out var tenant))
            {
                errors.Add($"SET feed '{feedId}' is bound to channel '{channelId}', which is not configured.");
                continue;
            }

            if (!bound.TryAdd((tenant, feedId), channelId)
                && bound[(tenant, feedId)] != channelId)
            {
                errors.Add(
                    $"SET feed '{feedId}' of tenant '{tenant}' is bound to channels '{bound[(tenant, feedId)]}' "
                    + $"and '{channelId}'.");
            }
        }

        return bound;
    }
}
