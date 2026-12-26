namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Refuses an authenticated request whose presented credentials the SCIM protocol does not accept.</summary>
internal static class ScimCallerCredentials
{
    private const string BasicScheme = "Basic";
    private const string BearerScheme = "Bearer";
    private const string Expires = "exp";
    private const string Issuer = "iss";
    private const string Audience = "aud";
    private const string ClientAuthentication = "appidacr";
    private const string AuthorizedPartyAuthentication = "azpacr";
    private const string PublicClient = "0";

    // WHY: RFC 7521 section 5.2 rejects an expired assertion subject to allowable clock skew. Five minutes is the
    // skew the ASP.NET Core token validation of the host allows by default, so a token it still accepts is not
    // refused here for a smaller skew.
    // https://www.rfc-editor.org/rfc/rfc7521#section-5.2
    private static readonly TimeSpan s_clockSkew = TimeSpan.FromMinutes(5);

    /// <summary>Returns whether the authenticated caller's credentials may be used for a SCIM request.</summary>
    internal static bool Accept(
        HttpContext http
    )
    {
        var user = http.User;
        if (!user.Identities.Any(identity => identity.IsAuthenticated))
        {
            return true;
        }

        var authorization = http.Request.Headers.Authorization.ToString();
        if (HasScheme(authorization, BasicScheme))
        {
            return AcceptsBasic(http.RequestServices, user);
        }

        return !HasScheme(authorization, BearerScheme)
            || AcceptsBearer(user, http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System);
    }

    private static bool HasScheme(
        string authorization,
        string scheme
    ) => authorization.Length > scheme.Length
        && authorization[scheme.Length] == ' '
        && authorization.StartsWith(scheme, StringComparison.OrdinalIgnoreCase);

    // WHY: RFC 7644 section 2 asks implementers to combine HTTP Basic authentication, a single static secret, with
    // other factors. The provider cannot observe further factors, so it refuses Basic unless the caller's channel
    // accepts it as the compatibility of a named client.
    // https://www.rfc-editor.org/rfc/rfc7644#section-2
    private static bool AcceptsBasic(
        IServiceProvider services,
        ClaimsPrincipal user
    )
    {
        if (ScimChannelRegistry.Of(services) is not { } registry)
        {
            return false;
        }

        try
        {
            return registry.Resolve(services, user, null, ScimChannelKind.Scim)
                .Channel.AcceptBasicAuthentication;
        }
        catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.Forbidden)
        {
            // WHY: The registry refuses and logs a caller without exactly one SCIM channel. No channel then accepts
            // Basic for this caller, so its credentials are refused like those of any other channel.
            return false;
        }
    }

    // WHY: RFC 7644 section 7.4 requires bearer tokens whose lifetime the provider can determine, and sections 2.1
    // and 7.3 point to RFC 7521 section 8, whose countermeasures rest on the issuer, audience and expiry that
    // section 5.2 makes mandatory. RFC 7644 section 2 also refuses tokens issued without client authentication;
    // Microsoft Entra states that case in appidacr or azpacr with the value 0.
    // https://www.rfc-editor.org/rfc/rfc7644#section-7.4
    // https://www.rfc-editor.org/rfc/rfc7521#section-5.2
    // https://learn.microsoft.com/en-us/entra/identity-platform/access-token-claims-reference
    private static bool AcceptsBearer(
        ClaimsPrincipal user,
        TimeProvider time
    )
    {
        if (user.FindFirst(Issuer) is null
            || user.FindFirst(Audience) is null
            || user.FindFirst(ClientAuthentication)
                ?.Value
            == PublicClient
            || user.FindFirst(AuthorizedPartyAuthentication)
                ?.Value
            == PublicClient
            || !long.TryParse(
                user.FindFirst(Expires)
                    ?.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var expires))
        {
            return false;
        }

        return expires
            > time
                .GetUtcNow()
                .Subtract(s_clockSkew)
                .ToUnixTimeSeconds();
    }
}
