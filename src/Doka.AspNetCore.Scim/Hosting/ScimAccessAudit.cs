namespace Doka.AspNetCore.Scim.Hosting;

internal static partial class ScimAccessAudit
{
    internal static RouteGroupBuilder ForEndpoints(
        IEndpointRouteBuilder endpoints
    ) => Observe(endpoints.MapGroup(string.Empty), standalone: true);

    internal static RouteGroupBuilder Observe(
        RouteGroupBuilder group,
        bool standalone = false
    )
    {
        ((IEndpointConventionBuilder)group).Finally(endpoint =>
        {
            // WHY: The complete provider already observes its outer request-target guard and the endpoints below it.
            if (standalone
                && endpoint
                    .Metadata
                    .OfType<ScimMappedFeatures>()
                    .Any())
            {
                return;
            }

            var next = ScimEndpointGuard.Wrap(
                endpoint.RequestDelegate
                ?? throw new InvalidOperationException("The SCIM endpoint has no request delegate."),
                !endpoint
                    .Metadata
                    .OfType<ScimEndpointGuard.OwnTransportCheck>()
                    .Any());

            var route = endpoint
                .Metadata
                .OfType<ScimAuditRoute>()
                .LastOrDefault();

            endpoint.RequestDelegate = http => http.RequestServices.GetService<IScimAccessAudit>() is { } consumer
                ? RecordAsync(http, next, consumer, route)
                : next(http);
        });

        return group;
    }

    private static async Task RecordAsync(
        HttpContext http,
        RequestDelegate next,
        IScimAccessAudit consumer,
        ScimAuditRoute route
    )
    {
        var context = ScimHttpOperationContext.For(http);
        var state = new ScimAccessEvidence();
        context.Set(state);
        var correlation = http.Features.Get<ScimRequestCorrelation>()
                ?.Id
            ?? Guid.Empty;

        if (correlation == Guid.Empty)
        {
            correlation = Guid.NewGuid();
            http.Features.Set(new ScimRequestCorrelation(correlation));
        }

        var outcome = "Unknown";
        int? status = null;
        try
        {
            await next(http)
                .ConfigureAwait(false);

            status = http.Response.StatusCode;
            outcome = status switch
            {
                ScimHttpStatusCodes.Accepted => "Accepted",
                ScimHttpStatusCodes.Unauthorized or ScimHttpStatusCodes.Forbidden => "Denied",
                ScimHttpStatusCodes.NotFound => "Unavailable",
                >= ScimHttpStatusCodes.InternalServerError => "TechnicalFailure",
                >= ScimHttpStatusCodes.BadRequest => "Rejected",
                ScimHttpStatusCodes.NotModified => "NotModified",
                _ => "ResponsePrepared",
            };
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            outcome = "ClientAborted";
            throw;
        }
        finally
        {
            context.Set<ScimAccessEvidence>(null);
            var clock = http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            var observation = new ScimAccessObservation(
                correlation,
                clock.GetUtcNow(),
                Operation(http.Request.Method, route),
                outcome,
                status,
                http.User.Identities.Any(identity => identity.IsAuthenticated),
                state.Tenant,
                state.Source,
                state.Actor,
                state.Effect
                ?? (state.Transaction.Outcome == ScimTransactionOutcome.Unknown
                    ? null
                    : state.Transaction.Outcome.ToString()));

            try
            {
                await consumer
                    .RecordAsync(observation, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch
            {
                // WHY: The audit runs after the response was prepared, and a failing audit consumer must not replace
                // the outcome or the original error of the request. Only the correlation is logged, because consumer
                // exceptions can carry the observed request data.
                AuditFailed(
                    http
                        .RequestServices
                        .GetRequiredService<ILoggerFactory>()
                        .CreateLogger(typeof(ScimAccessAudit)),
                    correlation);
            }
        }
    }

    private static string Operation(
        string method,
        ScimAuditRoute route
    )
    {
        if (route == ScimAuditRoute.Search
            || (route == ScimAuditRoute.Collection && method is ScimHttpMethods.Get or ScimHttpMethods.Head))
        {
            return "Search";
        }

        if (route == ScimAuditRoute.Bulk)
        {
            return "Bulk";
        }

        return method switch
        {
            ScimHttpMethods.Get => "Get", ScimHttpMethods.Post => "Post", ScimHttpMethods.Put => "Put",
            ScimHttpMethods.Patch => "Patch", ScimHttpMethods.Delete => "Delete",
            ScimHttpMethods.Head => "Head", ScimHttpMethods.Options => "Options", _ => "Other",
        };
    }

    [LoggerMessage(
        EventId = 1600,
        EventName = "ScimAccessAuditFailure",
        Level = LogLevel.Error,
        Message = "Access audit failed for SCIM correlation {CorrelationId}.")]
    private static partial void AuditFailed(
        ILogger logger,
        Guid correlationId
    );
}
