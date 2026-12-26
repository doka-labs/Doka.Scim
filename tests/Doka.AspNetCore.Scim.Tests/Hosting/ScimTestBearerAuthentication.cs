namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Authenticates a bearer token as the caller of that name and challenges every other request.</summary>
internal sealed class ScimTestBearerAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public ScimTestBearerAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : base(options, logger, encoder) { }

    /// <summary>Names the bearer scheme, which the provider requires of an anonymous caller's answer.</summary>
    protected override Task HandleChallengeAsync(
        AuthenticationProperties properties
    )
    {
        Response.Headers.WWWAuthenticate = Context.RequestServices.GetService<ScimProviderTestPolicy>()
                ?.Challenge
            ?? "Bearer";

        return base.HandleChallengeAsync(properties);
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        Claim[] claims;
        if (header.StartsWith("Basic ", StringComparison.Ordinal))
        {
            var credentials = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..]));
            claims = [new Claim(ClaimTypes.Name, credentials[..credentials.IndexOf(':', StringComparison.Ordinal)])];
        }
        else if (header.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            var token = header[7..];
            claims =
            [
                new Claim(ClaimTypes.Name, token),
                .. Context
                    .RequestServices
                    .GetService<ScimProviderTestPolicy>()
                    ?.TokenClaims
                    ?.Invoke(token)
                ?? ScimTestTokens.Valid(),
            ];
        }
        else
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);

        return Task.FromResult(
            AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}

/// <summary>
/// Never authenticates a caller; it only answers the challenge for hosts that set the caller themselves.
/// </summary>
/// <remarks>
/// WHY: The handler implements the interface directly, so that it needs no scheme options and no time provider; the
/// prerequisite tests remove the provider's time provider and still map the entry points.
/// </remarks>
internal sealed class ScimTestChallengeAuthentication : IAuthenticationHandler
{
    private HttpContext? _context;

    public Task InitializeAsync(
        AuthenticationScheme scheme,
        HttpContext context
    )
    {
        _context = context;
        return Task.CompletedTask;
    }

    public Task<AuthenticateResult> AuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());

    public Task ChallengeAsync(
        AuthenticationProperties? properties
    )
    {
        var response = Response();
        response.StatusCode = StatusCodes.Status401Unauthorized;
        response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }

    public Task ForbidAsync(
        AuthenticationProperties? properties
    )
    {
        Response()
            .StatusCode = StatusCodes.Status403Forbidden;

        return Task.CompletedTask;
    }

    private HttpResponse Response() => _context?.Response
        ?? throw new InvalidOperationException("The handler was not initialized.");
}

/// <summary>Answers the challenge with status 401 alone, without naming an HTTP authentication scheme.</summary>
internal sealed class ScimTestBareChallengeAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public ScimTestBareChallengeAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        => Task.FromResult(AuthenticateResult.NoResult());
}

internal static class ScimTestChallengeRegistration
{
    private const string Scheme = "challenge";

    /// <summary>Registers the challenge a provider host needs when its own middleware sets the caller.</summary>
    internal static void AddScimTestChallenge(
        this IServiceCollection services
    ) => services.AddAuthentication(options =>
    {
        options.AddScheme<ScimTestChallengeAuthentication>(Scheme, null);
        options.DefaultScheme = Scheme;
    });
}
