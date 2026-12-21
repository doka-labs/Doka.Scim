namespace Doka.AspNetCore.Scim;

internal static class ScimRequestPath
{
    internal static RouteGroupBuilder MapCollection(
        IEndpointRouteBuilder endpoints,
        string path
    )
    {
        var decoded = PathString.FromUriComponent(path)
                .Value
            ?? string.Empty;

        if (decoded
                .AsSpan()
                .IndexOfAny('?', '{', '}')
            < 0)
        {
            return endpoints.MapGroup(decoded);
        }

        // WHY: ASP.NET Core rejects question marks in literal route parts, even when escaped on the wire.
        var segments = decoded
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select((part, index) => RoutePatternFactory.Segment(
                part.Contains('?')
                    ? RoutePatternFactory.ParameterPart(
                        "scimCollectionSegment" + index.ToString(CultureInfo.InvariantCulture),
                        null,
                        RoutePatternParameterKind.Standard,
                        RoutePatternFactory.ParameterPolicy(new StringRouteConstraint(part)))
                    : RoutePatternFactory.LiteralPart(part)));

        return endpoints.MapGroup(RoutePatternFactory.Pattern(path, segments));
    }

    private static string? LastSegment(
        HttpContext http
    )
    {
        var target = http.Features.Get<IHttpRequestFeature>()
            ?.RawTarget;

        if (string.IsNullOrEmpty(target))
        {
            return null;
        }

        var path = target.AsSpan();
        var query = path.IndexOf('?');
        if (query >= 0)
        {
            path = path[..query];
        }

        path = path.TrimEnd('/');

        return Uri.UnescapeDataString(
            path[(path.LastIndexOf('/') + 1)..]
                .ToString());
    }

    internal static string ResolveItem(
        HttpContext http,
        string routeId
    )
    {
        if (!routeId.Contains("%2F", StringComparison.OrdinalIgnoreCase))
        {
            return routeId;
        }

        // WHY: Kestrel preserves escaped slashes in route values and decodes escaped percent signs.
        var decoded = LastSegment(http);
        if (decoded is not null
            && MatchesRoute(decoded, routeId))
        {
            return decoded;
        }

        throw new ScimProtocolException(
            ScimHttpStatusCodes.BadRequest,
            ScimErrorKeywords.InvalidSyntax,
            "The resource identifier must be a single path segment.");
    }

    private static bool MatchesRoute(
        string decoded,
        ReadOnlySpan<char> route
    )
    {
        foreach (var character in decoded)
        {
            if (character == '/'
                && route.StartsWith("%2F", StringComparison.OrdinalIgnoreCase))
            {
                route = route[3..];
                continue;
            }

            if (route.IsEmpty
                || route[0] != character)
            {
                return false;
            }

            route = route[1..];
        }

        return route.IsEmpty;
    }
}
