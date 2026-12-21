namespace Doka.AspNetCore.Scim.Bulk;

/// <summary>Maps the synchronous Bulk operation within an authenticated SCIM route group.</summary>
[PublicAPI]
public static class ScimBulkEndpoints
{
    // WHY: The mapping entry points stay classic extension methods. An extension block adds a public
    // compiler-generated marker type whose marker method takes the receiver as its first parameter, so reflection
    // over the public mapping methods of the assembly would report it as one more entry point.

    /// <summary>
    ///     Maps the collection using the trusted discovery scope and ordinary provisioning dispatcher.
    /// </summary>
    public static void MapScimBulk(
        this IEndpointRouteBuilder endpoints
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimBulk));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimBulk));
        new ScimHostPrerequisites(endpoints, nameof(MapScimBulk))
            .ResourceStore()
            .ProvisioningAccess()
            .DiscoveryAccess()
            .ClientAgreements()
            .AsyncResults();

        ScimAccessAudit
            .ForEndpoints(endpoints)
            .Map("/Bulk", HandleAsync)
            .WithMetadata(
                ScimAuditRoute.Bulk,
                new ScimBodyLimit(services => (services.GetService<ScimBulkOptions>() ?? ScimBulkOptions.Default)
                    .MaxPayloadBytes))
            .DisableCookieRedirect();
    }

    private static async Task HandleAsync(
        HttpContext http
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        if (http.User.Identities.All(identity => !identity.IsAuthenticated))
        {
            await http
                .ChallengeAsync()
                .ConfigureAwait(false);

            if (http.Response is { HasStarted: false, StatusCode: ScimHttpStatusCodes.Unauthorized })
            {
                await ScimHttpResponse
                    .ErrorAsync(http, ScimHttpStatusCodes.Unauthorized, "Authentication required.")
                    .ConfigureAwait(false);
            }

            return;
        }

        var context = ScimHttpOperationContext.For(http);
        var request = new ScimBulkOperationRequest
        {
            IsPost = http.Request.Method == ScimHttpMethods.Post,
            Admission = () => ScimAdmission.For(http),
            BodyLimits = ScimRequestBodyOptions.LimitsFor,
            ReadSelection = registry => ScimProjectionQuery.ReadSelection(http.Request, registry),
            ReadBodyAsync =
                (limit, bodyCancellationToken)
                    => ScimIdentityBody.ReadAsync(http.Request, limit, bodyCancellationToken),
            ResponseStarted = () => http.Response.HasStarted,
            TransportQualifiedAsync = () => ScimTransportSecurity.AcceptAsync(http),
            Async = ScimAsyncResponse.Channel(http, () => ScimAsyncReceptionFilter.Capture(http)),
        };

        try
        {
            var outcome = await ScimBulkOperation
                .ExecuteAsync(context, request, http.RequestAborted)
                .ConfigureAwait(false);

            await AnswerAsync(http, outcome)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error)
        {
            ApplyAllow(http);
            await ScimHttpResponse
                .ErrorAsync(http, error.Status, error.Message, error.ScimType)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimHttpResponse.CanReportDatabaseFailure(http, error))
        {
            ApplyAllow(http);
            await ScimHttpResponse
                .ErrorAsync(http, StatusCodes.Status500InternalServerError, "The Bulk request could not be confirmed.")
                .ConfigureAwait(false);
        }
        finally
        {
            context.Set<ScimBulkAllow>(null);
        }
    }

    private static Task AnswerAsync(
        HttpContext http,
        ScimBulkOperationOutcome outcome
    )
    {
        switch (outcome)
        {
            case { Answer: ScimBulkOperationAnswer.Method, Allow: { } allow }:
                return ScimMethodResponse.WriteMethodAsync(http, allow);

            case { Answer: ScimBulkOperationAnswer.Result, Result: { } result }:
                ApplyAllow(http);

                return ScimHttpResponse.WriteAsync(http, result);

            case { Answer: ScimBulkOperationAnswer.Accepted, Accepted: { } accepted }:
                ApplyAllow(http);
                ScimAsyncResponse.WriteAccepted(http.Response, accepted);

                return Task.CompletedTask;

            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>Reports the methods the Bulk endpoint allows once the core has recorded them.</summary>
    /// <remarks>
    ///     WHY: A started response already carries them, because every answer that starts one applies them first.
    /// </remarks>
    private static void ApplyAllow(
        HttpContext http
    )
    {
        if (!http.Response.HasStarted
            && ScimHttpOperationContext
                .For(http)
                .Get<ScimBulkAllow>() is { } allow)
        {
            http.Response.Headers.Allow = allow.Methods;
        }
    }
}
