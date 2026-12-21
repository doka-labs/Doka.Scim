namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     A failure of the idempotency rules, answered with the titles of the Idempotency-Key draft. Each problem has a
///     type of its own, so that its title is stable (RFC 9457 section 3.1.3).
/// </summary>
/// <remarks>
///     The draft names no problem type; its examples use one illustrative URL for every problem. Each type URI below
///     resolves to the section of the REST channel guide that explains how to resolve the problem (RFC 9457
///     section 4), so the body of the problem carries the link to its documentation (draft section 2.7).
/// </remarks>
internal sealed class ScimRestIdempotencyProblem : ScimProtocolException
{
    private const string TypePrefix =
        "https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#idempotency-key-";

    private ScimRestIdempotencyProblem(
        int status,
        string type,
        string title,
        string detail
    ) : base(status, null, detail)
    {
        Type = TypePrefix + type;
        Title = title;
    }

    /// <summary>Gets the problem type URI.</summary>
    internal string Type { get; }

    /// <summary>Gets the problem title, which is the same for every occurrence of the type.</summary>
    internal string Title { get; }

    /// <summary>The request lacks the key that the operation requires (draft section 2.7: 400).</summary>
    internal static ScimRestIdempotencyProblem Missing() => new(
        ScimHttpStatusCodes.BadRequest,
        "missing",
        "Idempotency-Key is missing",
        "This operation is idempotent and it requires correct usage of Idempotency Key.");

    /// <summary>The field is no structured field String (draft section 2.1: 400).</summary>
    internal static ScimRestIdempotencyProblem Malformed(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, "malformed", "Idempotency-Key is malformed", detail);

    /// <summary>The field is a String, but its value is no key this channel accepts (400).</summary>
    internal static ScimRestIdempotencyProblem Unacceptable(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, "unacceptable", "Idempotency-Key is unacceptable", detail);

    /// <summary>The key was used for a different request (draft section 2.7: 422).</summary>
    internal static ScimRestIdempotencyProblem Reused() => new(
        ScimHttpStatusCodes.UnprocessableContent,
        "reused",
        "Idempotency-Key is already used",
        "Idempotency Key must not be reused across different payloads of this operation.");

    /// <summary>The request with the key is still running (draft section 2.7: 409).</summary>
    internal static ScimRestIdempotencyProblem Outstanding() => new(
        ScimHttpStatusCodes.Conflict,
        "outstanding",
        "A request is outstanding for this Idempotency-Key",
        "A request with the same Idempotency-Key for the same operation is being processed or is outstanding.");
}
