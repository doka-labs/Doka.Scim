namespace Doka.Scim;

/// <summary>The authentication scheme types of RFC 7643 section 5.</summary>
[PublicAPI]
public static class ScimAuthenticationSchemeTypes
{
    /// <summary>OAuth 1.0.</summary>
    public const string OAuth = "oauth";

    /// <summary>OAuth 2.0.</summary>
    public const string OAuth2 = "oauth2";

    /// <summary>An OAuth bearer token.</summary>
    public const string OAuthBearerToken = "oauthbearertoken";

    /// <summary>HTTP Basic authentication.</summary>
    public const string HttpBasic = "httpbasic";

    /// <summary>HTTP Digest authentication.</summary>
    public const string HttpDigest = "httpdigest";
}
