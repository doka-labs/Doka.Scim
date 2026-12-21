namespace Doka.Scim.Protocol.Channels;

/// <summary>Collects the channels a host declares in code at registration.</summary>
[PublicAPI]
public sealed class ScimChannelsBuilder
{
    private readonly List<ScimChannel> _channels = [];
    private readonly List<(string FeedId, string ChannelId)> _feeds = [];

    internal ScimChannelsBuilder() { }

    internal IReadOnlyList<ScimChannel> Channels => _channels;

    internal IReadOnlyList<(string FeedId, string ChannelId)> Feeds => _feeds;

    /// <summary>
    ///     Gets or sets the absolute public SCIM service base of the channels. It is required when no host
    /// <see cref="IScimProvisioningAccessResolver" /> supplies the service base of an operation.
    /// </summary>
    public Uri? ServiceBase { get; set; }

    /// <summary>
    ///     Gets or sets the service capabilities that discovery describes when no host
    /// <see cref="IScimDiscoveryAccessResolver" /> exists. Without them the service configuration is not shown.
    /// </summary>
    public ScimServiceCapabilities? Capabilities { get; set; }

    /// <summary>Adds one channel. The start checks it together with every other registered channel.</summary>
    public ScimChannelsBuilder Add(
        ScimChannel channel
    )
    {
        ArgumentNullException.ThrowIfNull(channel);
        _channels.Add(channel);

        return this;
    }

    /// <summary>
    ///     Binds a SET feed of the channel's tenant to the channel it serves. A resource change reaches the feed only
    ///     when the channel may read a changed field, projected with the channel's read grants. The start fails for a
    ///     feed whose channel is not configured or that is bound to two channels of one tenant.
    /// </summary>
    /// <param name="feedId">The feed identifier that the host's feed authority resolves.</param>
    /// <param name="channelId">The configured channel whose view the feed receives.</param>
    public ScimChannelsBuilder AddFeed(
        string feedId,
        string channelId
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(feedId);
        ArgumentException.ThrowIfNullOrEmpty(channelId);
        _feeds.Add((feedId, channelId));

        return this;
    }
}
