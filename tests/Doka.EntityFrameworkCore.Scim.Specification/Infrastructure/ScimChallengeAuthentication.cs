using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Never authenticates a caller; it only answers the challenge that the provider requires of hosts whose own
///     middleware sets the caller.
/// </summary>
public sealed class ScimChallengeAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private const string SchemeName = "challenge";

    /// <summary>Creates the handler from the framework's services.</summary>
    public ScimChallengeAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : base(options, logger, encoder) { }

    /// <summary>Names the bearer scheme, which the provider requires of an anonymous caller's answer.</summary>
    protected override Task HandleChallengeAsync(
        AuthenticationProperties properties
    )
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }

    /// <summary>Registers the scheme as the host's default.</summary>
    public static void Register(
        IServiceCollection services
    ) => services
        .AddAuthentication(SchemeName)
        .AddScheme<AuthenticationSchemeOptions, ScimChallengeAuthentication>(SchemeName, _ => { });

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        => Task.FromResult(AuthenticateResult.NoResult());
}
