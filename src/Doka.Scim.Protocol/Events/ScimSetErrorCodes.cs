namespace Doka.Scim.Protocol.Events;

/// <summary>The Security Event Token error codes of RFC 8935 section 7.1.</summary>
[PublicAPI]
public static class ScimSetErrorCodes
{
    /// <summary>The request body cannot be parsed or is not a valid Security Event Token.</summary>
    /// <remarks>
    ///     The receiver reports it for a token it cannot parse, a missing or invalid claim, or an event it does not
    ///     accept. The transmitter does not send the same token again; its operator compares the claims and the event
    ///     types with the agreement for the feed.
    /// </remarks>
    public const string InvalidRequest = "invalid_request";

    /// <summary>A key used to encrypt or sign the Security Event Token is invalid or unknown.</summary>
    /// <remarks>
    ///     The receiver reports it when it does not know the key or when the signature or the encryption does not
    ///     verify. The transmitter's operator checks the exchanged keys and the key ID before the delivery is released
    ///     again.
    /// </remarks>
    public const string InvalidKey = "invalid_key";

    /// <summary>The issuer is invalid for the recipient.</summary>
    /// <remarks>
    ///     The receiver reports it when <c>iss</c> is not the issuer agreed for the feed. The two operators align the
    ///     issuer of the feed; sending the same token again fails the same way.
    /// </remarks>
    public const string InvalidIssuer = "invalid_issuer";

    /// <summary>The audience is invalid for the recipient.</summary>
    /// <remarks>
    ///     The receiver reports it when <c>aud</c> does not name it. The two operators align the audience of the feed;
    ///     sending the same token again fails the same way.
    /// </remarks>
    public const string InvalidAudience = "invalid_audience";

    /// <summary>The transmitter could not be authenticated.</summary>
    /// <remarks>
    ///     A peer reports it when it cannot authenticate the transmitter. This provider answers a caller without valid
    ///     HTTP credentials with 401 instead and does not send this code. The transmitter's operator checks its
    ///     credentials.
    /// </remarks>
    public const string AuthenticationFailed = "authentication_failed";

    /// <summary>The transmitter is not authorized to send the Security Event Token.</summary>
    /// <remarks>
    ///     A peer reports it when the transmitter is known but may not send the event. This provider does not send
    ///     this code. The transmitter's operator asks the receiver for the missing permission before the delivery is
    ///     released again.
    /// </remarks>
    public const string AccessDenied = "access_denied";

    /// <summary>Explains a code to the transmitter without naming a key, a claim value or a stored event.</summary>
    internal static string Describe(
        string code
    ) => code switch
    {
        InvalidKey => "The key that signed or encrypted the event is unknown or not accepted here.",
        InvalidIssuer => "The issuer of the event is not the one agreed for this feed.",
        InvalidAudience => "The audience of the event does not name this receiver.",
        AuthenticationFailed => "The transmitter could not be authenticated.",
        AccessDenied => "The transmitter may not send this event to this feed.",
        _ => "The body is not a security event that this feed accepts. Check its form, claims and event types.",
    };
}
