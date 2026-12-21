namespace Doka.AspNetCore.Scim.Async;

/// <summary>Passes an HTTP request to the asynchronous acceptance and writes its answers.</summary>
internal static class ScimAsyncResponse
{
    /// <summary>Gets what the acceptance needs from the request.</summary>
    /// <param name="http">The request.</param>
    /// <param name="reception">Gets the reception of the request at the point where the wait starts.</param>
    internal static ScimAsyncChannel Channel(
        HttpContext http,
        Func<ScimAsyncReception> reception
    ) => new(
        reception,
        () => ScimAdmission.For(http),
        http.Request.Headers.GetCommaSeparatedValues(ScimHttpHeaders.Prefer),
        (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText);

    /// <summary>Answers with the accepted state.</summary>
    internal static void WriteAccepted(
        HttpResponse response,
        ScimAsyncAccepted accepted
    )
    {
        response.StatusCode = StatusCodes.Status202Accepted;
        response.Headers[ScimHttpHeaders.SetTxn] = accepted.Transaction;
        response.Headers.Location = accepted.Location;
        if (accepted.Directory is { } directory)
        {
            // WHY: RFC 9264 registers the "linkset" relation for a resource that is a set of links.
            // https://www.rfc-editor.org/rfc/rfc9264
            response.Headers.Link = "<" + directory + ">; rel=\"linkset\"; type=\"application/linkset+json\"";
        }

        if (accepted.RespondAsync)
        {
            response.Headers[ScimHttpHeaders.PreferenceApplied] = ScimHttpPreferences.RespondAsync;
        }
        else if (accepted.AppliedWait is { } wait)
        {
            response.Headers[ScimHttpHeaders.PreferenceApplied] =
                "wait=" + ((long)wait.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Answers with the result of a write that completed within the wait budget.</summary>
    internal static Task WriteCompletedAsync(
        HttpContext http,
        ScimAsyncCompletion completed
    )
    {
        var result = completed.Result;
        http.Response.StatusCode = result.Status;
        if (completed.Location is { } location)
        {
            http.Response.Headers.Location = location;
        }

        if (completed.PatchNoContentTag is { } tag)
        {
            ScimHttpResponse.SetPatchNoContent(http.Response, result.Location, tag);

            return Task.CompletedTask;
        }

        if (result.Resource is not { } resource)
        {
            return Task.CompletedTask;
        }

        if (completed.Representation is not { } representation)
        {
            return ScimHttpResponse.WriteAsync(http, resource);
        }

        http.Response.Headers.ContentLocation = result.Location;

        return representation.WriteAsync(http);
    }
}
