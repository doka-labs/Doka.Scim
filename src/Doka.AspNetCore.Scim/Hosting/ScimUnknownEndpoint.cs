using Microsoft.AspNetCore.Routing.Template;

namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Answers paths below the mapped provider that no other route serves.</summary>
internal static class ScimUnknownEndpoint
{
    private static readonly ConditionalWeakTable<IReadOnlyList<Endpoint>, RestrictedRoute[]> s_restrictedRoutes = new();

    // WHY: The handler answers every path the same way, so it reads the whole path from the request. Binding the
    // parameter would turn the route into a described API endpoint in the OpenAPI document of the host.
    // ReSharper disable once RouteTemplates.RouteParameterIsNotPassedToMethod
    [SuppressMessage(
        "Usage",
        "ASP0018:Unused route parameter",
        Justification = "The route matches every path; the handler reads the path from the request.")]
    internal static void Map(
        IEndpointRouteBuilder endpoints
    ) => endpoints
        .Map("/{**scimUnknownPath}", HandleAsync)

        // WHY: The largest order ranks this route behind every route of the provider and of the host that
        // matches the same path, including host fallbacks, so it answers only what would otherwise match nothing.
        .WithOrder(int.MaxValue)
        .DisableCookieRedirect();

    private static async Task HandleAsync(
        HttpContext http
    )
    {
        if (RestrictedMethods(http) is { } allow)
        {
            // WHY: A route without a method restriction also matches paths whose own route only rejected the
            // method, and routing then no longer produces its 405. That answer is restored unchanged here.
            http.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            http.Response.Headers.Allow = allow;

            return;
        }

        // WHY: Authentication comes first, as for an unknown resource, so that anonymous callers cannot tell
        // mapped paths from unmapped ones.
        if (!await ScimMethodResponse
            .ChallengeUnlessAuthenticatedAsync(http)
            .ConfigureAwait(false))
        {
            return;
        }

        var answer = ScimUnknownPath.Answer(http.GetRouteValue("scimUnknownPath") as string);
        await ScimHttpResponse
            .ErrorAsync(http, answer.Status, answer.Message, answer.ScimType)
            .ConfigureAwait(false);
    }

    private static string? RestrictedMethods(
        HttpContext http
    )
    {
        var endpoints = http.RequestServices.GetRequiredService<EndpointDataSource>()
            .Endpoints;

        SortedSet<string>? methods = null;
        var values = new RouteValueDictionary();
        foreach (var route in s_restrictedRoutes.GetValue(endpoints, FindRestrictedRoutes))
        {
            values.Clear();
            if (route.Methods.Contains(http.Request.Method, StringComparer.OrdinalIgnoreCase)
                || !route.Matcher.TryMatch(http.Request.Path, values)
                || !SatisfiesConstraints(http, route.Pattern, values))
            {
                continue;
            }

            methods ??= new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            methods.UnionWith(route.Methods);
        }

        return methods is null
            ? null
            : string.Join(", ", methods);
    }

    private static RestrictedRoute[] FindRestrictedRoutes(
        IReadOnlyList<Endpoint> endpoints
    )
    {
        List<RestrictedRoute> routes = [];
        foreach (var endpoint in endpoints.OfType<RouteEndpoint>())
        {
            if (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()
                    ?.HttpMethods is not { Count: > 0 } methods)
            {
                continue;
            }

            var pattern = endpoint.RoutePattern;
            routes.Add(
                new RestrictedRoute(
                    new TemplateMatcher(new RouteTemplate(pattern), new RouteValueDictionary(pattern.Defaults)),
                    pattern,
                    methods));
        }

        return [.. routes];
    }

    private static bool SatisfiesConstraints(
        HttpContext http,
        RoutePattern pattern,
        RouteValueDictionary values
    )
    {
        if (pattern.ParameterPolicies.Count == 0)
        {
            return true;
        }

        var factory = http.RequestServices.GetRequiredService<ParameterPolicyFactory>();
        foreach (var (key, references) in pattern.ParameterPolicies)
        {
            var parameter = pattern.GetParameter(key);

            // WHY: Index access avoids the enumerator behind the list interface.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < references.Count; i++)
            {
                var reference = references[i];
                if (factory.Create(parameter, reference) is IRouteConstraint constraint
                    && !constraint.Match(http, null, key, values, RouteDirection.IncomingRequest))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private sealed record RestrictedRoute(
        TemplateMatcher Matcher,
        RoutePattern Pattern,
        IReadOnlyList<string> Methods
    );
}
