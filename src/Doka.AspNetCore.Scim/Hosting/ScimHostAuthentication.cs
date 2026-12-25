namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Checks that the host can authenticate and challenge the callers of the mapped provider.</summary>
internal static class ScimHostAuthentication
{
    private const string Remedy =
        "Register the host's authentication with AddAuthentication() and a scheme, and name a default "
        + "challenge scheme when more than one scheme is registered. The challenge scheme must answer with "
        + "status 401 and WWW-Authenticate instead of redirecting.";

    // WHY: The endpoints read the caller from HttpContext.User and challenge anonymous callers through the
    // host's scheme. Without a scheme that can answer the challenge every request would end in an unhandled
    // exception, so the missing prerequisite is reported when the provider is mapped.
    internal static void Require(
        IServiceProvider services,
        string entryPoint
    )
    {
        var registrations = services.GetRequiredService<IServiceProviderIsService>();
        if (!registrations.IsService(typeof(IAuthenticationService))
            || !registrations.IsService(typeof(IAuthenticationSchemeProvider)))
        {
            throw Missing($"{entryPoint} requires the host's authentication services.");
        }

        var options = services.GetRequiredService<IOptions<AuthenticationOptions>>()
            .Value;

        var schemes = options.Schemes.Count();
        if (schemes == 0)
        {
            throw Missing($"{entryPoint} requires a registered authentication scheme.");
        }

        if (schemes > 1
            && options.DefaultChallengeScheme is null
            && options.DefaultScheme is null)
        {
            throw Missing(
                $"{entryPoint} requires a default authentication challenge scheme among the registered schemes.");
        }

        RequireHttpChallenge(services, entryPoint);
    }

    // WHY: RFC 7644 section 2 requires the service provider to indicate its HTTP authentication schemes through
    // WWW-Authenticate, which RFC 7235 section 4.1 sends with status 401. A scheme that redirects to a login page,
    // like a cookie scheme, cannot name an HTTP scheme, so the provider refuses to map rather than inventing one.
    // The challenge runs once against a synthetic request while the endpoints are mapped. Mapping is synchronous and
    // comes before the host starts, so there is neither an asynchronous caller nor a token that could end the wait.
    // https://www.rfc-editor.org/rfc/rfc7644#section-2
    // https://www.rfc-editor.org/rfc/rfc7235#section-4.1
    private static void RequireHttpChallenge(
        IServiceProvider services,
        string entryPoint
    )
    {
        var scope = services.CreateAsyncScope();
        try
        {
            RequireHttpChallenge(new DefaultHttpContext { RequestServices = scope.ServiceProvider }, entryPoint);
        }
        finally
        {
            // WHY: A service of the host may support only asynchronous disposal, which a synchronous scope rejects.
            scope
                .DisposeAsync()
                .AsTask()
                .GetAwaiter()
                .GetResult();
        }
    }

    private static void RequireHttpChallenge(
        DefaultHttpContext probe,
        string entryPoint
    )
    {
        probe.Request.Method = HttpMethods.Get;
        probe.Request.Scheme = Uri.UriSchemeHttps;
        probe.Request.Host = new HostString("localhost");
        probe.Request.Path = "/";
        probe.Response.Body = Stream.Null;
        probe
            .ChallengeAsync()
            .GetAwaiter()
            .GetResult();

        if (probe.Response.StatusCode != StatusCodes.Status401Unauthorized
            || string.IsNullOrWhiteSpace(probe.Response.Headers.WWWAuthenticate))
        {
            throw Missing(
                $"{entryPoint} requires a default challenge that answers with status 401 and a WWW-Authenticate "
                + "header, as RFC 7644 section 2 requires.");
        }
    }

    private static InvalidOperationException Missing(
        string reason
    ) => new ScimFeatureDiagnostic("provider", ScimFeatureState.MissingPrerequisite, reason, Remedy)
        .ConfigurationError();
}
