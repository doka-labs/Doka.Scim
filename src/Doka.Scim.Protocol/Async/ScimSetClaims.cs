namespace Doka.Scim.Protocol.Async;

/// <summary>
///     The Security Event Token claims of RFC 8417, RFC 9493 and RFC 9967 that <c>JwtRegisteredClaimNames</c> lacks.
/// </summary>
[PublicAPI]
public static class ScimSetClaims
{
    /// <summary>The events of a Security Event Token.</summary>
    public const string Events = "events";

    /// <summary>The time the events occurred.</summary>
    public const string TimeOfEvent = "toe";

    /// <summary>The transaction the events belong to.</summary>
    public const string TransactionId = "txn";

    /// <summary>The subject identifier of RFC 9493.</summary>
    public const string SubjectId = "sub_id";
}
