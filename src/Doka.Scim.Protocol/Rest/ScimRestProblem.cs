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

    /// <summary>Answers a protocol failure; its SCIM error keyword travels as the member "scimType".</summary>
    /// <remarks>
    ///     WHY: A refused write of a lower rank conflicts with the current state of the record, which a REST client
    ///     answers as a conflict; SCIM keeps 403 for it (D-055).
    /// </remarks>
    internal static ScimRestOutcome From(
        ScimProtocolException error
    ) => error switch
    {
        ScimRestIdempotencyProblem idempotency => Create(
            error.Status,
            idempotency.Type,
            idempotency.Title,
            error.Message,
            null),
        ScimChannelRankRefusal => Create(
            ScimHttpStatusCodes.Conflict,
            Blank,
            Title(ScimHttpStatusCodes.Conflict),
            error.Message,
            null),
        _ => Create(error.Status, Blank, Title(error.Status), error.Message, error.ScimType),
    };

    /// <summary>Answers a failure that has no protocol exception, such as one the transport detects.</summary>
    internal static ScimRestOutcome Create(
        int status,
        string detail
    ) => Create(status, Blank, Title(status), detail, null);

    private static ScimRestOutcome Create(
        int status,
        string type,
        string title,
        string detail,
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

        if (scimType is not null)
        {
            problem[ScimMessageMembers.ScimType] = scimType;
        }

        return new ScimRestOutcome
        {
            Status = status,
            Body = JsonSerializer.SerializeToUtf8Bytes(problem),
            IsProblem = true,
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
