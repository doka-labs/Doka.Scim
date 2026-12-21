namespace Doka.Scim.Protocol.Events;

/// <summary>The Security Event Token error codes of RFC 8935 section 7.1.</summary>
[PublicAPI]
public static class ScimSetErrorCodes
{
    /// <summary>The request body cannot be parsed or is not a valid Security Event Token.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>A key used to encrypt or sign the Security Event Token is invalid or unknown.</summary>
    public const string InvalidKey = "invalid_key";

    /// <summary>The issuer is invalid for the recipient.</summary>
    public const string InvalidIssuer = "invalid_issuer";

    /// <summary>The audience is invalid for the recipient.</summary>
    public const string InvalidAudience = "invalid_audience";

    /// <summary>The transmitter could not be authenticated.</summary>
    public const string AuthenticationFailed = "authentication_failed";

    /// <summary>The transmitter is not authorized to send the Security Event Token.</summary>
    public const string AccessDenied = "access_denied";
}
