namespace Doka.AspNetCore.Scim.Provisioning;

internal static class ScimProvisioningDispatcher
{
    private static readonly string[] s_queryParameters =
    [
        ScimMessageMembers.Filter, ScimMessageMembers.SortBy, ScimMessageMembers.SortOrder,
        ScimMessageMembers.StartIndex, ScimMessageMembers.Count, ScimMessageMembers.Cursor,
    ];

    /// <summary>
    ///     Dispatches a request to a resource, or to the subject alias when <paramref name="type" /> is null.
    /// </summary>
    internal static async Task DispatchAsync(
        HttpContext http,
        ScimResourceTypeDefinition? type,
        string? id,
        int maxBodyBytes,
        ScimResourceTypeDefinition[]? aliasTypes,
        CancellationToken cancellationToken
    )
    {
        ScimResourceOperationRequest request;
        try
        {
            request = Prepare(http, type, id, maxBodyBytes, aliasTypes);
        }
        catch (ScimProtocolException) when (aliasTypes is not null)
        {
            await ScimSubjectLocation
                .ResolveAsync(http, aliasTypes)
                .ConfigureAwait(false);

            throw;
        }

        ScimResourceOperationOutcome outcome;
        try
        {
            outcome = await ScimResourceOperation
                .ExecuteAsync(ScimHttpOperationContext.For(http), request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (error.Location is { } location)
        {
            if (!http.Response.HasStarted
                && !http.Response.Headers.ContainsKey(ScimHttpHeaders.Location))
            {
                http.Response.Headers.Location = location;
            }

            throw;
        }

        await AnswerAsync(http, outcome)
            .ConfigureAwait(false);
    }

    /// <summary>Checks the request before the operation and describes it to the operation.</summary>
    private static ScimResourceOperationRequest Prepare(
        HttpContext http,
        ScimResourceTypeDefinition? type,
        string? id,
        int maxBodyBytes,
        ScimResourceTypeDefinition[]? aliasTypes
    )
    {
        // WHY: SCIM has no partial PUT; a range would otherwise replace the whole resource.
        // https://www.rfc-editor.org/rfc/rfc9110#section-14.5
        if (HttpMethods.IsPut(http.Request.Method)
            && http.Request.Headers.ContentRange.Count > 0)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                null,
                "A PUT with Content-Range is not supported.");
        }

        RejectResourceQuery(http.Request);
        var reception = ScimAsyncReceptionFilter.Capture(http);

        return new ScimResourceOperationRequest
        {
            Type = type,
            Id = id,
            AliasTypes = aliasTypes,
            MediaType = ScimHttpResponse.NegotiateMediaType(http.Request),
            Conditions = ScimRequestConditions.Fields(http.Request.Headers),
            Admission = ScimAdmission.For(http),
            BodyLimits = ScimRequestBodyOptions.LimitsFor,
            ReadSelection = () => ScimProjectionQuery.ReadSelection(http.Request),
            ReadBodyAsync =
                bodyCancellationToken => ScimIdentityBody.ReadAsync(http.Request, maxBodyBytes, bodyCancellationToken),
            ResponseStarted = () => http.Response.HasStarted,
            Async = ScimAsyncResponse.Channel(http, () => reception),
            BoundSubject = location => ScimSubjectLocation.Capture(http, location),
        };
    }

    // WHY: RFC 7644 section 3.4.2.1 lets a provider answer queries against a single resource object, and this one
    // does not. Ignoring the query would return a resource the filter excludes, so a query parameter on a resource
    // read answers 501, which section 3.12 names for an operation the provider does not support.
    // https://www.rfc-editor.org/rfc/rfc7644#section-3.4.2.1
    // https://www.rfc-editor.org/rfc/rfc7644#section-3.12
    private static void RejectResourceQuery(
        HttpRequest request
    )
    {
        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && s_queryParameters.Any(request.Query.ContainsKey))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "Queries against a single resource are not supported.");
        }
    }

    private static Task AnswerAsync(
        HttpContext http,
        ScimResourceOperationOutcome outcome
    )
    {
        var response = http.Response;
        switch (outcome)
        {
            case { Answer: ScimResourceOperationAnswer.Redirect }:
                response.Headers.Location = outcome.Location + http.Request.QueryString;
                response.StatusCode = outcome.Status;

                return Task.CompletedTask;

            case { Answer: ScimResourceOperationAnswer.Read, Representation: { } read }:
                if (outcome.Location is { } subject)
                {
                    response.Headers.Location = subject;
                }

                response.StatusCode = outcome.Status;
                response.Headers.ContentLocation = outcome.ContentLocation;

                return read.WriteReadAsync(http, outcome.Cache, outcome.LastModified);

            case { Answer: ScimResourceOperationAnswer.Write }:
                response.StatusCode = outcome.Status;
                if (outcome.Location is { } location)
                {
                    response.Headers.Location = location;
                }

                return AnswerWriteAsync(http, outcome);

            case { Answer: ScimResourceOperationAnswer.Accepted, Accepted: { } accepted }:
                ScimAsyncResponse.WriteAccepted(response, accepted);

                return Task.CompletedTask;

            case { Answer: ScimResourceOperationAnswer.Completed, Completed: { } completed }:
                return ScimAsyncResponse.WriteCompletedAsync(http, completed);

            default:
                return Task.CompletedTask;
        }
    }

    private static Task AnswerWriteAsync(
        HttpContext http,
        ScimResourceOperationOutcome outcome
    )
    {
        if (outcome is not { Representation: { } representation, ContentLocation: { } contentLocation })
        {
            return Task.CompletedTask;
        }

        if (outcome.PatchNoContent)
        {
            ScimHttpResponse.SetPatchNoContent(http.Response, contentLocation, representation.EntityTag);

            return Task.CompletedTask;
        }

        http.Response.Headers.ContentLocation = contentLocation;

        return representation.WriteAsync(http, outcome.LastModified);
    }
}
