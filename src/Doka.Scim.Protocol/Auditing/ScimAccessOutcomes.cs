namespace Doka.Scim.Protocol.Auditing;

/// <summary>The outcomes of an access observation.</summary>
internal static class ScimAccessOutcomes
{
    internal const string Accepted = "Accepted";
    internal const string Canceled = "Canceled";
    internal const string ClientAborted = "ClientAborted";
    internal const string Completed = "Completed";
    internal const string TechnicalFailure = "TechnicalFailure";
    internal const string Unavailable = "Unavailable";
    internal const string Unknown = "Unknown";
    private const string Denied = "Denied";
    private const string NotModified = "NotModified";
    private const string Rejected = "Rejected";
    private const string ResponsePrepared = "ResponsePrepared";

    /// <summary>Names the outcome that a status stands for.</summary>
    internal static string Of(
        int status
    ) => status switch
    {
        ScimHttpStatusCodes.Accepted => Accepted,
        ScimHttpStatusCodes.Unauthorized or ScimHttpStatusCodes.Forbidden => Denied,
        ScimHttpStatusCodes.NotFound => Unavailable,
        >= ScimHttpStatusCodes.InternalServerError => TechnicalFailure,
        >= ScimHttpStatusCodes.BadRequest => Rejected,
        ScimHttpStatusCodes.NotModified => NotModified,
        _ => ResponsePrepared,
    };
}
