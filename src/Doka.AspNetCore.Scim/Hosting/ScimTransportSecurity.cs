namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Rejects unqualified transport before authentication and SCIM processing.</summary>
[PublicAPI]
public static class ScimTransportSecurity
{
    /// <param name="app">The request pipeline of the host.</param>
    extension(
        IApplicationBuilder app
    )
    {
        /// <summary>
        ///     Requires a direct TLS handshake or, when configured, positive verification by the scoped proxy
        ///     authority.
        /// </summary>
        /// <remarks>A request over any other transport is answered with status 403 and a SCIM error.</remarks>
        public IApplicationBuilder UseScimTransportSecurity()
        {
            ArgumentNullException.ThrowIfNull(app);

            return app.Use(async (http, next) =>
            {
                if (await AcceptAsync(http, http.RequestAborted)
                    .ConfigureAwait(false))
                {
                    http.Features.Set(Verified.Instance);
                    await next(http)
                        .ConfigureAwait(false);

                    return;
                }

                await RejectAsync(http)
                    .ConfigureAwait(false);
            });
        }
    }

    // WHY: The request is refused before authentication, so the answer names the requirement of the service and
    // nothing about the caller, the route or the host's transport topology.
    internal static Task RejectAsync(
        HttpContext http
    )
    {
        http.Response.Headers.CacheControl = "no-store";

        return ScimHttpResponse.ErrorAsync(
            http,
            StatusCodes.Status403Forbidden,
            "This service requires a connection secured with TLS.");
    }

    internal static Task<bool> AcceptAsync(
        HttpContext http,
        CancellationToken cancellationToken
    )
    {
        if (http.Features.Get<Verified>() is not null)
        {
            return Task.FromResult(true);
        }

        var proxy = http.RequestServices.GetService<IScimProxyTransportAuthority>();

        return proxy?.AcceptAsync(http, cancellationToken)
            ?? Task.FromResult(
                http.Features.Get<ITlsHandshakeFeature>()
                    ?.Protocol is SslProtocols.Tls12 or SslProtocols.Tls13);
    }

    private sealed class Verified
    {
        internal static readonly Verified Instance = new();
    }
}
