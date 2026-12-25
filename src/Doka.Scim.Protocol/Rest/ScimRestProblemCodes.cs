namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     The values of the member <c>code</c> in the problem details of a REST channel. The type URI of such a problem
///     is <see cref="ScimRestChannelOptions.ProblemTypeBase" /> followed by the code.
/// </summary>
/// <remarks>
///     A problem that says no more than its status has the type <c>about:blank</c> and no code (RFC 9457 section
///     4.2.1). A denied request and a missing record are such problems, so an answer does not tell a hidden record
///     from a missing one.
/// </remarks>
[PublicAPI]
public static class ScimRestProblemCodes
{
    /// <summary>The body is a JSON object, but the channel cannot store it as a record (422).</summary>
    public const string InvalidRow = "invalid-row";

    /// <summary>The change would leave the record without its key (422).</summary>
    public const string MissingKey = "missing-key";

    /// <summary>A member key of a group record matches no user (422).</summary>
    public const string MissingMember = "missing-member";

    /// <summary>The body is no JSON, or no JSON object where the channel needs a record (400).</summary>
    public const string MalformedBody = "malformed-body";

    /// <summary>The key matches several records (409).</summary>
    public const string AmbiguousKey = "ambiguous-key";

    /// <summary>The record changed while the request ran (409).</summary>
    public const string ConcurrentChange = "concurrent-change";

    /// <summary>A channel with a higher rank wrote the current value of a field (409).</summary>
    public const string Outranked = "outranked";

    /// <summary>The request lacks the Idempotency-Key its method requires (400).</summary>
    public const string IdempotencyKeyMissing = "idempotency-key-missing";

    /// <summary>The Idempotency-Key field is no structured field String (400).</summary>
    public const string IdempotencyKeyMalformed = "idempotency-key-malformed";

    /// <summary>The Idempotency-Key is empty or too long (400).</summary>
    public const string IdempotencyKeyUnacceptable = "idempotency-key-unacceptable";

    /// <summary>The Idempotency-Key was used for another request (422).</summary>
    public const string IdempotencyKeyReused = "idempotency-key-reused";

    /// <summary>The first request with the Idempotency-Key still runs (409).</summary>
    public const string IdempotencyKeyOutstanding = "idempotency-key-outstanding";

    /// <summary>The SCIM error keyword <c>invalidFilter</c>.</summary>
    public const string InvalidFilter = "invalid-filter";

    /// <summary>The SCIM error keyword <c>tooMany</c>.</summary>
    public const string TooMany = "too-many";

    /// <summary>The SCIM error keyword <c>uniqueness</c>.</summary>
    public const string Uniqueness = "uniqueness";

    /// <summary>The SCIM error keyword <c>mutability</c>.</summary>
    public const string Mutability = "mutability";

    /// <summary>The SCIM error keyword <c>invalidSyntax</c>.</summary>
    public const string InvalidSyntax = "invalid-syntax";

    /// <summary>The SCIM error keyword <c>invalidPath</c>.</summary>
    public const string InvalidPath = "invalid-path";

    /// <summary>The SCIM error keyword <c>noTarget</c>.</summary>
    public const string NoTarget = "no-target";

    /// <summary>The SCIM error keyword <c>invalidValue</c>.</summary>
    public const string InvalidValue = "invalid-value";

    /// <summary>The SCIM error keyword <c>sensitive</c>.</summary>
    public const string Sensitive = "sensitive";

    /// <summary>The SCIM error keyword <c>invalidCursor</c>.</summary>
    public const string InvalidCursor = "invalid-cursor";

    /// <summary>The SCIM error keyword <c>expiredCursor</c>.</summary>
    public const string ExpiredCursor = "expired-cursor";

    /// <summary>The SCIM error keyword <c>invalidCount</c>.</summary>
    public const string InvalidCount = "invalid-count";

    /// <summary>Another SCIM error keyword, which the member <c>scimType</c> names.</summary>
    public const string ScimError = "scim-error";
}
