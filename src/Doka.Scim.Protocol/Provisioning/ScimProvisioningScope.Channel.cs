namespace Doka.Scim.Protocol.Provisioning;

public sealed partial class ScimProvisioningScope
{
    /// <summary>The longest channel identifier the store keeps.</summary>
    internal const int MaximumChannelIdLength = 128;

    private ScimChannelBinding? _channel;

    /// <summary>
    ///     Gets the configured channel that performs this operation, or null when the host configures no channels.
    /// </summary>
    /// <remarks>
    ///     With a channel, the store records the channel as the origin of each field it writes, refuses a write of a
    ///     lower rank, and reports the version and the modification time of the channel.
    /// </remarks>
    public string? ChannelId => _channel?.Id;

    internal IScimChannelFields? ChannelFields => _channel?.Fields;

    /// <summary>Returns a copy performed by one configured channel of the tenant.</summary>
    internal ScimProvisioningScope WithChannel(
        string channelId,
        IScimChannelFields fields
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        ArgumentNullException.ThrowIfNull(fields);
        if (channelId.Length > MaximumChannelIdLength
            || !fields.Channels.Contains(channelId, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                "Expected a configured channel identifier of at most 128 characters.",
                nameof(channelId));
        }

        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy._channel = new ScimChannelBinding(channelId, fields);

        return copy;
    }

    private sealed record ScimChannelBinding(
        string Id,
        IScimChannelFields Fields
    );
}
