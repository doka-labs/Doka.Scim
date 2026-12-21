namespace Doka.Scim.Protocol.Async;

/// <summary>The JOSE values of RFC 7518 and RFC 8417 that the IdentityModel constants lack.</summary>
[PublicAPI]
public static class ScimJoseValues
{
    /// <summary>The RSAES-OAEP key encryption with SHA-256 of RFC 7518.</summary>
    public const string RsaOaep256 = "RSA-OAEP-256";

    /// <summary>The media type of a Security Event Token of RFC 8417.</summary>
    public const string SecurityEventJwt = "secevent+jwt";
}
