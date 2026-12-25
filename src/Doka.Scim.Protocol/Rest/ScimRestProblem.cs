namespace Doka.Scim.Protocol.Rest;

/// <summary>Answers a failed REST request with a problem detail of RFC 9457.</summary>
internal static class ScimRestProblem
{
    private const string Blank = "about:blank";

    // WHY: With the type "about:blank" the title is the recommended phrase of the status (RFC 9457 section 4.2.1).
    private static readonly FrozenDictionary<int, string> s_titles = new Dictionary<int, string>
    {
        [ScimHttpStatusCodes.BadRequest] = "Bad Request",
        [ScimHttpStatusCodes.Unauthorized] = "Unauthorized",
        [ScimHttpStatusCodes.Forbidden] = "Forbidden",
        [ScimHttpStatusCodes.NotFound] = "Not Found",
        [ScimHttpStatusCodes.MethodNotAllowed] = "Method Not Allowed",
        [ScimHttpStatusCodes.RequestTimeout] = "Request Timeout",
        [ScimHttpStatusCodes.Conflict] = "Conflict",
        [ScimHttpStatusCodes.Gone] = "Gone",
        [ScimHttpStatusCodes.PreconditionFailed] = "Precondition Failed",
        [ScimHttpStatusCodes.ContentTooLarge] = "Content Too Large",
        [ScimHttpStatusCodes.UriTooLong] = "URI Too Long",
        [ScimHttpStatusCodes.UnsupportedMediaType] = "Unsupported Media Type",
        [ScimHttpStatusCodes.UnprocessableContent] = "Unprocessable Content",
        [ScimHttpStatusCodes.FailedDependency] = "Failed Dependency",
        [ScimHttpStatusCodes.PreconditionRequired] = "Precondition Required",
        [ScimHttpStatusCodes.TooManyRequests] = "Too Many Requests",
        [ScimHttpStatusCodes.InternalServerError] = "Internal Server Error",
        [ScimHttpStatusCodes.NotImplemented] = "Not Implemented",
        [ScimHttpStatusCodes.BadGateway] = "Bad Gateway",
        [ScimHttpStatusCodes.ServiceUnavailable] = "Service Unavailable",
    }.ToFrozenDictionary();

    // WHY: The title of a type must not change from occurrence to occurrence (RFC 9457 section 3.1.3), so it belongs
    // to the code and not to the failure.
    private static readonly FrozenDictionary<string, string> s_codeTitles = new Dictionary<string, string>
    {
        [ScimRestProblemCodes.InvalidRow] = "The record is invalid",
        [ScimRestProblemCodes.MissingKey] = "The record has no key",
        [ScimRestProblemCodes.MissingMember] = "A member does not exist",
        [ScimRestProblemCodes.MalformedBody] = "The body is malformed",
        [ScimRestProblemCodes.AmbiguousKey] = "The key is ambiguous",
        [ScimRestProblemCodes.ConcurrentChange] = "The record changed concurrently",
        [ScimRestProblemCodes.Outranked] = "A higher rank holds the field",
        [ScimRestProblemCodes.IdempotencyKeyMissing] = "Idempotency-Key is missing",
        [ScimRestProblemCodes.IdempotencyKeyMalformed] = "Idempotency-Key is malformed",
        [ScimRestProblemCodes.IdempotencyKeyUnacceptable] = "Idempotency-Key is unacceptable",
        [ScimRestProblemCodes.IdempotencyKeyReused] = "Idempotency-Key is already used",
        [ScimRestProblemCodes.IdempotencyKeyOutstanding] = "A request is outstanding for this Idempotency-Key",
        [ScimRestProblemCodes.InvalidFilter] = "The filter is invalid",
        [ScimRestProblemCodes.TooMany] = "The request matches too much",
        [ScimRestProblemCodes.Uniqueness] = "The value is already in use",
        [ScimRestProblemCodes.Mutability] = "The field cannot be changed",
        [ScimRestProblemCodes.InvalidSyntax] = "The structure is invalid",
        [ScimRestProblemCodes.InvalidPath] = "The path is invalid",
        [ScimRestProblemCodes.NoTarget] = "The path selects nothing",
        [ScimRestProblemCodes.InvalidValue] = "The value is invalid",
        [ScimRestProblemCodes.Sensitive] = "The URI carries sensitive data",
        [ScimRestProblemCodes.InvalidCursor] = "The cursor is invalid",
        [ScimRestProblemCodes.ExpiredCursor] = "The cursor has expired",
        [ScimRestProblemCodes.InvalidCount] = "The count is invalid",
        [ScimRestProblemCodes.ScimError] = "The SCIM operation failed",
    }.ToFrozenDictionary();

    /// <summary>
    ///     Answers a protocol failure. A failure whose meaning goes beyond its status carries the member "code" and
    ///     the type URI of that code; its SCIM error keyword travels as the member "scimType".
    /// </summary>
    /// <remarks>
    ///     WHY: A refused write of a lower rank conflicts with the current state of the record, which a REST client
    ///     answers as a conflict; SCIM keeps 403 for it (D-055).
    /// </remarks>
    internal static ScimRestOutcome From(
        ScimProtocolException error,
        ScimRestChannelOptions channel
    ) => error is ScimChannelRankRefusal
        ? Create(ScimHttpStatusCodes.Conflict, ScimRestProblemCodes.Outranked, error.Message, null, channel)
        : Create(error.Status, Code(error), error.Message, error.ScimType, channel);

    /// <summary>Answers a failure that says no more than its status, such as one the transport detects.</summary>
    internal static ScimRestOutcome Create(
        int status,
        string detail
    ) => Create(status, Blank, Title(status), detail, null, null);

    /// <summary>Answers the retry of a refused request with the status and the code of the first answer.</summary>
    /// <param name="status">The recorded status.</param>
    /// <param name="code">The recorded problem code, or null when the problem had none.</param>
    /// <param name="channel">The channel that answers.</param>
    internal static ScimRestOutcome Replay(
        int status,
        string? code,
        ScimRestChannelOptions channel
    ) => Create(
        status,
        code,
        "The first request with this Idempotency-Key was refused with this problem.",
        null,
        channel);

    /// <summary>Gets the title of a problem code.</summary>
    private static string TitleOf(
        string code
    ) => s_codeTitles[code];

    private static string? Code(
        ScimProtocolException error
    ) => error is ScimRestProblemException problem
        ? problem.Code
        : error.ScimType switch
        {
            null => null,
            ScimErrorKeywords.InvalidFilter => ScimRestProblemCodes.InvalidFilter,
            ScimErrorKeywords.TooMany => ScimRestProblemCodes.TooMany,
            ScimErrorKeywords.Uniqueness => ScimRestProblemCodes.Uniqueness,
            ScimErrorKeywords.Mutability => ScimRestProblemCodes.Mutability,
            ScimErrorKeywords.InvalidSyntax => ScimRestProblemCodes.InvalidSyntax,
            ScimErrorKeywords.InvalidPath => ScimRestProblemCodes.InvalidPath,
            ScimErrorKeywords.NoTarget => ScimRestProblemCodes.NoTarget,
            ScimErrorKeywords.InvalidValue => ScimRestProblemCodes.InvalidValue,
            ScimErrorKeywords.Sensitive => ScimRestProblemCodes.Sensitive,
            ScimErrorKeywords.InvalidCursor => ScimRestProblemCodes.InvalidCursor,
            ScimErrorKeywords.ExpiredCursor => ScimRestProblemCodes.ExpiredCursor,
            ScimErrorKeywords.InvalidCount => ScimRestProblemCodes.InvalidCount,

            // WHY: A host store may raise a keyword outside the registered ones; the answer still needs a type.
            _ => ScimRestProblemCodes.ScimError,
        };

    private static ScimRestOutcome Create(
        int status,
        string? code,
        string detail,
        string? scimType,
        ScimRestChannelOptions channel
    ) => code is null
        ? Create(status, Blank, Title(status), detail, null, scimType)
        : Create(status, channel.ProblemTypeBase.AbsoluteUri + code, TitleOf(code), detail, code, scimType);

    private static ScimRestOutcome Create(
        int status,
        string type,
        string title,
        string detail,
        string? code,
        string? scimType
    )
    {
        var problem = new JsonObject
        {
            ["type"] = type,
            ["title"] = title,
            ["status"] = status,
            ["detail"] = detail,
        };

        if (code is not null)
        {
            problem["code"] = code;
        }

        if (scimType is not null)
        {
            problem[ScimMessageMembers.ScimType] = scimType;
        }

        return new ScimRestOutcome
        {
            Status = status,
            Body = JsonSerializer.SerializeToUtf8Bytes(problem),
            IsProblem = true,
            ProblemCode = code,
        };
    }

    private static string Title(
        int status
    ) => s_titles.GetValueOrDefault(
        status,
        status < ScimHttpStatusCodes.InternalServerError
            ? "Client Error"
            : "Server Error");
}
