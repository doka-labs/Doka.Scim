namespace Doka.Scim.Protocol;

/// <summary>The HTTP status codes of RFC 9110 and its extensions that SCIM responses use.</summary>
[PublicAPI]
public static class ScimHttpStatusCodes
{
    /// <summary>200 OK (RFC 9110 section 15.3.1).</summary>
    public const int Ok = 200;

    /// <summary>201 Created (RFC 9110 section 15.3.2).</summary>
    public const int Created = 201;

    /// <summary>202 Accepted (RFC 9110 section 15.3.3).</summary>
    public const int Accepted = 202;

    /// <summary>204 No Content (RFC 9110 section 15.3.5).</summary>
    public const int NoContent = 204;

    /// <summary>300 Multiple Choices (RFC 9110 section 15.4.1).</summary>
    public const int MultipleChoices = 300;

    /// <summary>304 Not Modified (RFC 9110 section 15.4.5).</summary>
    public const int NotModified = 304;

    /// <summary>308 Permanent Redirect (RFC 9110 section 15.4.9).</summary>
    public const int PermanentRedirect = 308;

    /// <summary>400 Bad Request (RFC 9110 section 15.5.1).</summary>
    public const int BadRequest = 400;

    /// <summary>401 Unauthorized (RFC 9110 section 15.5.2).</summary>
    public const int Unauthorized = 401;

    /// <summary>403 Forbidden (RFC 9110 section 15.5.4).</summary>
    public const int Forbidden = 403;

    /// <summary>404 Not Found (RFC 9110 section 15.5.5).</summary>
    public const int NotFound = 404;

    /// <summary>405 Method Not Allowed (RFC 9110 section 15.5.6).</summary>
    public const int MethodNotAllowed = 405;

    /// <summary>408 Request Timeout (RFC 9110 section 15.5.9).</summary>
    public const int RequestTimeout = 408;

    /// <summary>409 Conflict (RFC 9110 section 15.5.10).</summary>
    public const int Conflict = 409;

    /// <summary>410 Gone (RFC 9110 section 15.5.11).</summary>
    public const int Gone = 410;

    /// <summary>412 Precondition Failed (RFC 9110 section 15.5.13).</summary>
    public const int PreconditionFailed = 412;

    /// <summary>413 Content Too Large (RFC 9110 section 15.5.14).</summary>
    public const int ContentTooLarge = 413;

    /// <summary>414 URI Too Long (RFC 9110 section 15.5.15).</summary>
    public const int UriTooLong = 414;

    /// <summary>415 Unsupported Media Type (RFC 9110 section 15.5.16).</summary>
    public const int UnsupportedMediaType = 415;

    /// <summary>422 Unprocessable Content (RFC 9110 section 15.5.21).</summary>
    public const int UnprocessableContent = 422;

    /// <summary>424 Failed Dependency (RFC 4918).</summary>
    public const int FailedDependency = 424;

    /// <summary>428 Precondition Required (RFC 6585).</summary>
    public const int PreconditionRequired = 428;

    /// <summary>429 Too Many Requests (RFC 6585).</summary>
    public const int TooManyRequests = 429;

    /// <summary>500 Internal Server Error (RFC 9110 section 15.6.1).</summary>
    public const int InternalServerError = 500;

    /// <summary>501 Not Implemented (RFC 9110 section 15.6.2).</summary>
    public const int NotImplemented = 501;

    /// <summary>502 Bad Gateway (RFC 9110 section 15.6.3).</summary>
    public const int BadGateway = 502;

    /// <summary>503 Service Unavailable (RFC 9110 section 15.6.4).</summary>
    public const int ServiceUnavailable = 503;
}
