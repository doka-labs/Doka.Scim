namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The channel that wrote the current value of a field, with the rank it held for that write.</summary>
internal sealed record ScimFieldOrigin(
    string ChannelId,
    int? Rank
);
