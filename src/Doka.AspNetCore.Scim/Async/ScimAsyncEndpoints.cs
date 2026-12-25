namespace Doka.AspNetCore.Scim.Async;

/// <summary>Maps the protected RFC 9967 completion endpoint.</summary>
[PublicAPI]
public static class ScimAsyncEndpoints
{
    // WHY: The members extend two receiver types. Two extension blocks in one class raise CA1708 with the
    // current code analyzers, and the public class keeps its name, so these members keep the classic syntax.

    /// <summary>Maps authenticated GET and HEAD for an individual durable completion.</summary>
    public static void MapScimAsyncResults(
        this IEndpointRouteBuilder endpoints
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimAsyncResults));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimAsyncResults));
        var prerequisites = new ScimHostPrerequisites(endpoints, nameof(MapScimAsyncResults));
        if (prerequisites.AsyncResults())
        {
            prerequisites.ProvisioningAccess();
        }

        var routes = ScimAccessAudit.ForEndpoints(endpoints);
        routes
            .Map("/AsyncResults/{txn}", (HttpContext http, string txn) => HandleAsync(http, txn, null))
            .DisableCookieRedirect();

        routes
            .Map("/AsyncResults/{txn}/{index}", HandleAsync)
            .DisableCookieRedirect();
    }

    private static async Task HandleAsync(
        HttpContext http,
        string txn,
        string? index
    )
    {
        if (!await ScimMethodResponse
            .ChallengeUnlessAuthenticatedAsync(http)
            .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var request = new ScimAsyncResultRequest
            {
                Transaction = txn,
                Index = index,
                Method = http.Request.Method,
                Conditions = ScimRequestConditions.Fields(http.Request.Headers),
                Admission = () => ScimAdmission.For(http),
                TransportQualifiedAsync =
                    cancellationToken => ScimTransportSecurity.AcceptAsync(http, cancellationToken),
            };

            var outcome = await ScimAsyncResultOperation
                .ExecuteAsync(ScimHttpOperationContext.For(http), request, http.RequestAborted)
                .ConfigureAwait(false);

            await AnswerAsync(http, outcome)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error)
        {
            await ScimHttpResponse
                .ErrorAsync(http, error.Status, error.Message, error.ScimType)
                .ConfigureAwait(false);
        }
    }

    private static Task AnswerAsync(
        HttpContext http,
        ScimAsyncResultOutcome outcome
    )
    {
        switch (outcome)
        {
            case { Answer: ScimAsyncResultAnswer.Method, Allow: { } allow }:
                return ScimMethodResponse.WriteMethodAsync(http, allow);

            case { Answer: ScimAsyncResultAnswer.Pending, Transaction: { } pending }:
                http.Response.Headers[ScimHttpHeaders.SetTxn] = pending;
                http.Response.StatusCode = StatusCodes.Status202Accepted;

                return Task.CompletedTask;

            case { Answer: ScimAsyncResultAnswer.Selected, Representation: { } selected }:
                http.Response.StatusCode = outcome.Status;

                return selected.WriteAsync(http, outcome.Modified);

            default:
                return Task.CompletedTask;
        }
    }
}
