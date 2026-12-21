namespace Doka.Scim.Protocol;

/// <summary>The HTTP status codes of RFC 9110 and its extensions that SCIM responses use.</summary>
[PublicAPI]
public static class ScimHttpStatusCodes
{
    /// <summary>200 OK.</summary>
    public const int Ok = 200;

    /// <summary>201 Created.</summary>
    public const int Created = 201;

    /// <summary>202 Accepted.</summary>
    public const int Accepted = 202;

    /// <summary>204 No Content.</summary>
    public const int NoContent = 204;

    /// <summary>300 Multiple Choices.</summary>
    public const int MultipleChoices = 300;

    /// <summary>304 Not Modified.</summary>
    public const int NotModified = 304;

    /// <summary>308 Permanent Redirect.</summary>
    public const int PermanentRedirect = 308;

    /// <summary>400 Bad Request.</summary>
    public const int BadRequest = 400;

    /// <summary>401 Unauthorized.</summary>
    public const int Unauthorized = 401;

    /// <summary>403 Forbidden.</summary>
    public const int Forbidden = 403;

    /// <summary>404 Not Found.</summary>
    public const int NotFound = 404;

    /// <summary>405 Method Not Allowed.</summary>
    public const int MethodNotAllowed = 405;

    /// <summary>408 Request Timeout.</summary>
    public const int RequestTimeout = 408;

    /// <summary>409 Conflict.</summary>
    public const int Conflict = 409;

    /// <summary>410 Gone.</summary>
    public const int Gone = 410;

    /// <summary>412 Precondition Failed.</summary>
    public const int PreconditionFailed = 412;

    /// <summary>413 Content Too Large.</summary>
    public const int ContentTooLarge = 413;

    /// <summary>414 URI Too Long.</summary>
    public const int UriTooLong = 414;

    /// <summary>415 Unsupported Media Type.</summary>
    public const int UnsupportedMediaType = 415;

    /// <summary>422 Unprocessable Content.</summary>
    public const int UnprocessableContent = 422;

    /// <summary>424 Failed Dependency (RFC 4918).</summary>
    public const int FailedDependency = 424;

    /// <summary>428 Precondition Required (RFC 6585).</summary>
    public const int PreconditionRequired = 428;

    /// <summary>429 Too Many Requests (RFC 6585).</summary>
    public const int TooManyRequests = 429;

    /// <summary>500 Internal Server Error.</summary>
    public const int InternalServerError = 500;

    /// <summary>501 Not Implemented.</summary>
    public const int NotImplemented = 501;

    /// <summary>502 Bad Gateway.</summary>
    public const int BadGateway = 502;

    /// <summary>503 Service Unavailable.</summary>
    public const int ServiceUnavailable = 503;
}
