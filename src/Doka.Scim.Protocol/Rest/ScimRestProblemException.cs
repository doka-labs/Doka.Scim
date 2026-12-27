namespace Doka.Scim.Protocol.Rest;

/// <summary>A failure of a REST request whose meaning goes beyond its status, named by a problem code.</summary>
internal sealed class ScimRestProblemException : ScimProtocolException
{
    private ScimRestProblemException(
        int status,
        string code,
        string detail,
        string? scimType = null
    ) : base(status, scimType, detail)
    {
        Code = code;
    }

    /// <summary>Gets the problem code, one of <see cref="ScimRestProblemCodes" />.</summary>
    internal string Code { get; }

    /// <summary>The body is a JSON object the channel cannot store as a record.</summary>
    /// <remarks>
    ///     WHY: The syntax of the body is correct and its media type is understood, so the status is 422, not 400.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-15.5.21
    /// </remarks>
    internal static ScimRestProblemException InvalidRow(
        string detail,
        string? scimType = ScimErrorKeywords.InvalidValue
    ) => new(ScimHttpStatusCodes.UnprocessableContent, ScimRestProblemCodes.InvalidRow, detail, scimType);

    /// <summary>The change would leave the record without its key.</summary>
    internal static ScimRestProblemException MissingKey() => new(
        ScimHttpStatusCodes.UnprocessableContent,
        ScimRestProblemCodes.MissingKey,
        "The key field must name the addressed key.",
        ScimErrorKeywords.InvalidValue);

    /// <summary>A member key of a group record matches no user.</summary>
    internal static ScimRestProblemException MissingMember() => new(
        ScimHttpStatusCodes.UnprocessableContent,
        ScimRestProblemCodes.MissingMember,
        "A member key matches no user.",
        ScimErrorKeywords.InvalidValue);

    /// <summary>The body is no JSON object.</summary>
    internal static ScimRestProblemException MalformedBody(
        string detail
    ) => new(
        ScimHttpStatusCodes.BadRequest,
        ScimRestProblemCodes.MalformedBody,
        detail,
        ScimErrorKeywords.InvalidSyntax);

    /// <summary>A key selects several records.</summary>
    internal static ScimRestProblemException AmbiguousKey() => new(
        ScimHttpStatusCodes.Conflict,
        ScimRestProblemCodes.AmbiguousKey,
        "The key matches several records.");

    /// <summary>The record changed between the read and the write of the request.</summary>
    internal static ScimRestProblemException ConcurrentChange() => new(
        ScimHttpStatusCodes.Conflict,
        ScimRestProblemCodes.ConcurrentChange,
        "The record changed while the request ran.");

    /// <summary>The request lacks the key that its method requires (draft section 2.7: 400).</summary>
    internal static ScimRestProblemException IdempotencyKeyMissing() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimRestProblemCodes.IdempotencyKeyMissing,
        "This operation is idempotent and it requires correct usage of Idempotency Key.");

    /// <summary>The field is no structured field String (draft section 2.1: 400).</summary>
    internal static ScimRestProblemException IdempotencyKeyMalformed(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, ScimRestProblemCodes.IdempotencyKeyMalformed, detail);

    /// <summary>The field is a String, but its value is no key this channel accepts (400).</summary>
    internal static ScimRestProblemException IdempotencyKeyUnacceptable(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, ScimRestProblemCodes.IdempotencyKeyUnacceptable, detail);

    /// <summary>The key was used for a different request (draft section 2.7: 422).</summary>
    internal static ScimRestProblemException IdempotencyKeyReused() => new(
        ScimHttpStatusCodes.UnprocessableContent,
        ScimRestProblemCodes.IdempotencyKeyReused,
        "Idempotency Key must not be reused across different payloads of this operation.");

    /// <summary>The request with the key has no recorded answer (draft section 2.7: 409).</summary>
    internal static ScimRestProblemException IdempotencyKeyOutstanding() => new(
        ScimHttpStatusCodes.Conflict,
        ScimRestProblemCodes.IdempotencyKeyOutstanding,
        "A request with the same Idempotency-Key for the same operation is being processed or is outstanding.");
}
