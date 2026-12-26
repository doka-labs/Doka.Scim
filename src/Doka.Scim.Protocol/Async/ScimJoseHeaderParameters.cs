namespace Doka.Scim.Protocol.Async;

/// <summary>The JOSE header parameters of RFC 7515 and RFC 7797 that <c>JwtHeaderParameterNames</c> lacks.</summary>
[PublicAPI]
public static class ScimJoseHeaderParameters
{
    /// <summary>The extensions a recipient must understand.</summary>
    public const string Critical = "crit";

    /// <summary>Whether the payload is base64url-encoded; absent means true (RFC 7797 section 3).</summary>
    public const string Base64UrlEncodePayload = "b64";
}
