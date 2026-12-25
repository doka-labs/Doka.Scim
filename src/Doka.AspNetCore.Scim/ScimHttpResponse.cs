namespace Doka.AspNetCore.Scim;

internal static class ScimHttpResponse
{
    internal static void SetPatchNoContent(
        HttpResponse response,
        string location,
        string entityTag
    )
    {
        response.StatusCode = StatusCodes.Status204NoContent;
        response.Headers.ContentLocation = location;
        response.Headers.ETag = entityTag;
        response.Headers.AppendCommaSeparatedValues(
            ScimHttpHeaders.Vary,
            ScimHttpHeaders.Accept,
            ScimHttpHeaders.AcceptEncoding);
    }

    internal static bool CanReportDatabaseFailure(
        HttpContext http,
        Exception error
    ) => ScimDatabaseFailure.CanReport(error, http.Response.HasStarted, http.RequestAborted);

    /// <summary>
    ///     Answers with an error in the format of the endpoint; HTTP 500 is logged and its detail carries advice to the
    ///     client.
    /// </summary>
    internal static Task ErrorAsync(
        HttpContext http,
        int status,
        string detail,
        string? scimType = null
    )
    {
        if (status == ScimHttpStatusCodes.InternalServerError)
        {
            detail = ScimFailureAdvice.Report(http, detail);
        }

        return WriteErrorAsync(http, status, detail, scimType);
    }

    /// <summary>
    ///     Writes an error whose detail is complete: a problem detail on a REST route, a SCIM error everywhere else.
    /// </summary>
    internal static Task WriteErrorAsync(
        HttpContext http,
        int status,
        string detail,
        string? scimType = null
    )
    {
        // WHY: The guard and the transport check answer before the handler of a route runs, but the clients of the REST
        // channel read every error as a problem detail.
        // https://www.rfc-editor.org/rfc/rfc9457#section-3
        if (http
            .GetEndpoint()
            ?.Metadata
            .GetMetadata<ScimRestEndpoints.ProblemDetailErrors>() is not null)
        {
            return ScimRestEndpoints.WriteAsync(http, ScimRestProblem.Create(status, detail));
        }

        http.Response.StatusCode = status;

        return WriteAsync(http, ScimErrorDocument.Create(status, detail, scimType));
    }

    private static byte[] Serialize(
        JsonObject document
    ) => JsonSerializer.SerializeToUtf8Bytes(document);

    internal static async Task WriteAsync(
        HttpContext http,
        JsonObject document
    )
    {
        http.Response.Headers.AppendCommaSeparatedValues(ScimHttpHeaders.Vary, ScimHttpHeaders.Accept);
        http.Response.ContentType = NegotiateMediaType(http.Request);
        var content = Serialize(document);
        http.Response.ContentLength = content.Length;
        if (http.Request.Method == ScimHttpMethods.Head)
        {
            await http
                .Response
                .StartAsync(http.RequestAborted)
                .ConfigureAwait(false);

            return;
        }

        await http
            .Response
            .Body
            .WriteAsync(content, http.RequestAborted)
            .ConfigureAwait(false);
    }

    internal static string NegotiateMediaType(
        HttpRequest request
    )
    {
        const string scim = "application/scim+json";
        const string json = "application/json";
        var accept = request.GetTypedHeaders()
            .Accept;

        return accept is { Count: > 0 } && Quality(accept, scim) == 0 && Quality(accept, json) > 0
            ? json
            : scim;
    }

    private static double Quality(
        IList<MediaTypeHeaderValue> accept,
        string mediaType
    )
    {
        var best = -1;
        double quality = 0;

        // WHY: Index access avoids the enumerator behind the list interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < accept.Count; i++)
        {
            var range = accept[i];
            var name = range.MediaType.Value;
            if (range.Parameters.Any(parameter => !parameter.Name.Equals("q", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var specificity = name switch
            {
                _ when string.Equals(name, mediaType, StringComparison.OrdinalIgnoreCase) => 2,
                _ when string.Equals(name, "application/*", StringComparison.OrdinalIgnoreCase) => 1,
                "*/*" => 0,
                _ => -1,
            };

            if (specificity >= 0
                && specificity >= best)
            {
                var value = range.Quality ?? 1;
                quality = specificity == best
                    ? Math.Max(quality, value)
                    : value;

                best = specificity;
            }
        }

        return quality;
    }
}
