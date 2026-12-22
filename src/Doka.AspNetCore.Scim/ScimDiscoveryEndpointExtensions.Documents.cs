namespace Doka.AspNetCore.Scim;

public static partial class ScimDiscoveryEndpointExtensions
{
    // WHY: A discovery mapping on its own carries no description of the resource routes. Item routes mapped beside
    // it by this library issue and evaluate entity tags, so their presence decides what the document may claim.
    private static bool ServesResourceItems(
        HttpContext http
    )
    {
        var (beside, depth) = Beside(http);

        return beside.Any(endpoint
            => endpoint.Metadata.GetMetadata<ScimResourceCatalog>() is { ResourceTypes.IsEmpty: false }
            && endpoint.RoutePattern.PathSegments.Count > depth + 1
            && endpoint.RoutePattern.PathSegments[^1] is { Parts: [RoutePatternParameterPart { Name: "id" }] });
    }

    // WHY: The server rejects a Bulk body above its own limit before the provider reads it, so the published budget
    // must not exceed that limit. Size-limit metadata on the Bulk route replaces the server-wide limit there;
    // otherwise this request carries the server-wide limit. Null means the server sets no limit.
    private static long? BulkServerLimit(
        HttpContext http
    )
    {
        var (beside, depth) = Beside(http);
        var bulk = beside.FirstOrDefault(endpoint => endpoint.RoutePattern.PathSegments.Count == depth + 1
            && endpoint
                .Metadata
                .OfType<ScimAuditRoute>()
                .Contains(ScimAuditRoute.Bulk));

        var serverWide = http.Features.Get<IHttpMaxRequestBodySizeFeature>()
            ?.MaxRequestBodySize;

        return bulk is null
            ? serverWide
            : ScimBodyLimit.ServerLimit(bulk, serverWide);
    }

    private static (IEnumerable<RouteEndpoint> Endpoints, int Depth) Beside(
        HttpContext http
    )
    {
        if (http.GetEndpoint() is not RouteEndpoint discovery)
        {
            return ([], 0);
        }

        var root = discovery.RoutePattern.PathSegments;
        var depth = root.Count
            - (discovery.Metadata.GetMetadata<ScimHelpRoute>() is null
                ? 1
                : 2);

        var endpoints = http
            .RequestServices
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.PathSegments.Count > depth
                && Enumerable
                    .Range(0, depth)
                    .All(index => SameSegment(root[index], endpoint.RoutePattern.PathSegments[index])));

        return (endpoints, depth);
    }

    private static bool SameSegment(
        RoutePatternPathSegment first,
        RoutePatternPathSegment second
    ) => first.Parts.Count == second.Parts.Count
        && first
            .Parts
            .Zip(second.Parts)
            .All(pair => pair switch
            {
                (RoutePatternLiteralPart left, RoutePatternLiteralPart right) => string.Equals(
                    left.Content,
                    right.Content,
                    StringComparison.OrdinalIgnoreCase),
                (RoutePatternParameterPart left, RoutePatternParameterPart right) => string.Equals(
                    left.Name,
                    right.Name,
                    StringComparison.OrdinalIgnoreCase),
                (RoutePatternSeparatorPart left, RoutePatternSeparatorPart right) => left.Content == right.Content,
                _ => false,
            });
}
