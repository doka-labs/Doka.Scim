namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Completes the detail of an answer with HTTP 500 with advice that names no internals.</summary>
/// <remarks>
///     WHY: RFC 7644 section 3.12 asks for helpful debugging advice in a 500. The provider cannot name the cause,
///     which can carry request data, so it says how to establish the outcome and gives the correlation ID under which
///     the log of the host holds the failure.
///     https://www.rfc-editor.org/rfc/rfc7644#section-3.12
/// </remarks>
internal static partial class ScimFailureAdvice
{
    /// <summary>Logs the answer under its correlation ID and returns the detail with the advice.</summary>
    internal static string Report(
        HttpContext http,
        string detail
    )
    {
        Answered(
            http
                .RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(ScimFailureAdvice)),
            ScimRequestCorrelation.For(http)
                .Id,
            detail);

        return Describe(http, detail);
    }

    /// <summary>Returns the detail with the advice for a failure that the caller logs itself.</summary>
    internal static string Describe(
        HttpContext http,
        string detail
    )
    {
        var next = IsRead(http)
            ? "Repeat the request."
            : "The outcome may be unknown: read the resource before repeating the request.";

        return $"{detail} {next} If the failure persists, give the service provider the correlation ID "
            + $"{ScimRequestCorrelation.For(http).Id:D}.";
    }

    private static bool IsRead(
        HttpContext http
    ) => http.Request.Method is ScimHttpMethods.Get or ScimHttpMethods.Head
        || (http
                .GetEndpoint()
                ?.Metadata
                .OfType<ScimAuditRoute>()
                .LastOrDefault()
            ?? ScimAuditRoute.Ordinary)
        == ScimAuditRoute.Search;

    [LoggerMessage(
        EventId = 1604,
        EventName = "ScimFailureAnswered",
        Level = LogLevel.Error,
        Message = "A SCIM request was answered with HTTP 500 under correlation {CorrelationId}: {Detail}")]
    private static partial void Answered(
        ILogger logger,
        Guid correlationId,
        string detail
    );
}
