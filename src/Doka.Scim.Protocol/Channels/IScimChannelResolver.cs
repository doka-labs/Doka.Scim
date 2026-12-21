namespace Doka.Scim.Protocol.Channels;

/// <summary>Maps a caller to a configured channel when no configured caller match applies.</summary>
[PublicAPI]
public interface IScimChannelResolver
{
    /// <summary>
    ///     Returns the id of a configured channel for the caller, or null when the code knows no channel.
    /// </summary>
    /// <remarks>The provider consults this only after every configured caller match failed for the caller.</remarks>
    string? ResolveChannelId(
        ClaimsPrincipal caller
    );
}
