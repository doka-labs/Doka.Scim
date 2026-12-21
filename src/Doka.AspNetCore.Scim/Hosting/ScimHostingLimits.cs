namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>
///     Installs SCIM-specific target validation and exposes actual native limits without overwriting existing host
///     settings.
/// </summary>
[PublicAPI]
public static class ScimHostingLimits
{
    // WHY: The members extend two receiver types. Two extension blocks in one class raise CA1708 with the
    // current code analyzers, and the public class keeps its name, so these members keep the classic syntax.

    /// <summary>
    ///     Enables native Kestrel diagnostics and applies only overrides deliberately supplied by the host. At startup
    ///     a warning names each SCIM route whose Kestrel request body limit is below the provider's own limit.
    /// </summary>
    public static IWebHostBuilder UseScimKestrelHosting(
        this IWebHostBuilder builder,
        Action<KestrelServerLimits>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (configure is not null)
        {
            builder.ConfigureKestrel(options => configure(options.Limits));
        }

        return builder.ConfigureServices(services =>
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ScimBodyLimitDiagnostic>());
            services.TryAddSingleton(provider =>
            {
                var limits = provider.GetRequiredService<IOptions<KestrelServerOptions>>()
                    .Value.Limits;

                return new ScimKestrelLimits(
                    limits.MaxRequestLineSize,
                    limits.MaxRequestHeadersTotalSize,
                    limits.MaxRequestHeaderCount,
                    limits.RequestHeadersTimeout,
                    limits.MinRequestBodyDataRate,
                    limits.MinResponseDataRate);
            });
        });
    }

    /// <summary>
    ///     Applies the limit to every endpoint in the selected SCIM route group, before request validation and
    ///     provisioning.
    /// </summary>
    public static RouteGroupBuilder WithScimRequestTargetLimit(
        this RouteGroupBuilder endpoints
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostOptions.Require(((IEndpointRouteBuilder)endpoints).ServiceProvider, nameof(WithScimRequestTargetLimit));

        ((IEndpointConventionBuilder)endpoints).Finally(endpoint =>
        {
            var next = endpoint.RequestDelegate
                ?? throw new InvalidOperationException("The SCIM route has no request delegate.");

            endpoint.RequestDelegate = http =>
            {
                var limit = http.RequestServices.GetService<ScimRequestTargetOptions>()
                        ?.MaximumBytes
                    ?? ScimRequestTargetOptions.DefaultMaximumBytes;

                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
                var target = http.Features.Get<IHttpRequestFeature>()
                    ?.RawTarget;

                if (string.IsNullOrEmpty(target))
                {
                    throw new InvalidOperationException(
                        "The HTTP server must supply the original SCIM request target.");
                }

                if (Encoding.UTF8.GetByteCount(target) > limit)
                {
                    http.Response.Headers.CacheControl = "no-store";
                    return ScimHttpResponse.ErrorAsync(
                        http,
                        ScimHttpStatusCodes.UriTooLong,
                        "The request target exceeds the configured length.");
                }

                return next(http);
            };
        });

        return endpoints;
    }
}
