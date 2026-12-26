namespace Doka.AspNetCore.Scim.Hosting;

internal static class ScimAccessAudit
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

            endpoint.RequestDelegate = http => http.RequestServices.GetService<IScimAccessAudit>() is not null
                ? RecordAsync(http, next, route)
                : next(http);
        });

        return group;
    }

    private static async Task RecordAsync(
        HttpContext http,
        RequestDelegate next,
        ScimAuditRoute route
    )
    {
        var context = ScimHttpOperationContext.For(http);
        var state = new ScimAccessEvidence();
        context.Set(state);
        var correlation = ScimRequestCorrelation.For(http)
            .Id;

        ScimAccessTrail.MarkObserved();
        var outcome = ScimAccessOutcomes.Unknown;
        int? status = null;
        try
        {
            await next(http)
                .ConfigureAwait(false);

            status = http.Response.StatusCode;
            outcome = ScimAccessOutcomes.Of(http.Response.StatusCode);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            outcome = ScimAccessOutcomes.ClientAborted;
            throw;
        }
        finally
        {
            context.Set<ScimAccessEvidence>(null);
            var call = new ScimAccessCall(
                ScimAccessOrigin.Request,
                correlation,
                Operation(http.Request.Method, route),
                http.User.Identities.Any(identity => identity.IsAuthenticated));

            await ScimAccessTrail
                .Of(http.RequestServices)
                .RecordAsync(call, outcome, status, state)
                .ConfigureAwait(false);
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
            return ScimAccessOperations.Search;
        }

        return route == ScimAuditRoute.Bulk
            ? ScimAccessOperations.Bulk
            : ScimAccessOperations.Of(method);
    }
}
