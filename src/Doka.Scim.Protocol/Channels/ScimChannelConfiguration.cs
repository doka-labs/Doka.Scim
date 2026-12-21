namespace Doka.Scim.Protocol.Channels;

/// <summary>Channels registered on the host, each with the catalog its field paths resolve against.</summary>
internal sealed class ScimChannelConfiguration
{
    internal List<(ScimResourceCatalog Catalog, ScimChannel Channel)> Entries { get; } = [];

    /// <summary>Gets the SET feeds bound to the channel each one serves.</summary>
    internal List<(string FeedId, string ChannelId)> Feeds { get; } = [];

    /// <summary>Gets or sets the public service base of channels whose access no host resolver supplies.</summary>
    internal Uri? ServiceBase { get; set; }

    /// <summary>Gets or sets the service capabilities of discovery when no host discovery resolver exists.</summary>
    internal ScimServiceCapabilities? Capabilities { get; set; }
}
