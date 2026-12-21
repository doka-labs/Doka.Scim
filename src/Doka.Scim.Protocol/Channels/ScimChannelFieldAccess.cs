namespace Doka.Scim.Protocol.Channels;

/// <summary>Access of a channel to one field. A field without an entry is hidden.</summary>
[Flags]
internal enum ScimChannelFieldAccess
{
    Hidden = 0,
    Read = 1,
    Write = 2,
}
