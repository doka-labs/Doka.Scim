namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>
///     Validates an incoming connection against the host's configured TLS termination and protected backend topology.
/// </summary>
[PublicAPI]
public interface IScimProxyTransportAuthority
{
    /// <summary>
    ///     Confirms origin TLS, authenticated forwarding peer, permitted chain and integrity of its security metadata.
    /// </summary>
    Task<bool> AcceptAsync(
        HttpContext context,
        CancellationToken cancellationToken
    );
}
