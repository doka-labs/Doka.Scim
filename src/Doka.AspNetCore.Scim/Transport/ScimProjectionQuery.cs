namespace Doka.AspNetCore.Scim.Transport;

internal static class ScimProjectionQuery
{
    private static readonly ConditionalWeakTable<ScimSchemaRegistry, FrozenDictionary<string, string[]>> s_prefixes =
        new();

    internal static (string[]? Include, string[]? Exclude) ReadSelection(
        HttpRequest request,
        ScimSchemaRegistry? registry = null
    )
    {
        if (request.Query.ContainsKey(ScimMessageMembers.Attributes)
            && request.Query.ContainsKey(ScimMessageMembers.ExcludedAttributes))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "Only one attribute projection can be specified.");
        }

        return (Paths(ScimMessageMembers.Attributes), Paths(ScimMessageMembers.ExcludedAttributes));

        string[]? Paths(
            string name
        )
        {
            if (!request.Query.TryGetValue(name, out var values))
            {
                return null;
            }

            var paths = Read(request, name, [.. values.Select(value => value ?? string.Empty)], registry);
            if (paths.Any(path => !ScimFilterParser.TryParsePath(path, out _)))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidPath,
                    "Invalid attribute selection.");
            }

            return paths;
        }
    }

    internal static string[] Read(
        HttpRequest request,
        string name,
        string[] values,
        ScimSchemaRegistry? registry = null
    )
    {
        var query = request.QueryString.Value;
        if (query is null
            || !query.Contains("%2C", StringComparison.OrdinalIgnoreCase))
        {
            return ScimSearchRequest.SplitProjection(values);
        }

        var metadata = request.HttpContext.GetEndpoint()
            ?.Metadata;

        registry ??= metadata?.GetMetadata<ScimSchemaRegistry>()
            ?? metadata?.GetMetadata<ScimResourceCatalog>()
                ?.Schemas;

        if (registry is null)
        {
            return ScimSearchRequest.SplitProjection(values);
        }

        var prefixes = s_prefixes.GetValue(registry, BuildPrefixes);
        if (prefixes.Count == 0)
        {
            return ScimSearchRequest.SplitProjection(values);
        }

        List<string> paths = [];
        var ordinal = 0;
        foreach (var parameter in new QueryStringEnumerable(query))
        {
            if (!parameter
                .DecodeName()
                .Span
                .Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (ordinal >= values.Length)
            {
                throw InvalidQuery();
            }

            var expected = values[ordinal++]
                .AsSpan();

            var encoded = parameter.EncodedValue.Span;
            foreach (var range in encoded.Split(','))
            {
                if (range.Start.Value != 0)
                {
                    if (expected.IsEmpty
                        || expected[0] != ',')
                    {
                        throw InvalidQuery();
                    }

                    expected = expected[1..];
                }

                var chunk = encoded[range]
                    .ToString();

                var decoded = Uri.UnescapeDataString(chunk.Replace('+', ' '));
                if (!expected.StartsWith(decoded, StringComparison.Ordinal))
                {
                    throw InvalidQuery();
                }

                expected = expected[decoded.Length..];
                AddPaths(decoded, prefixes, paths);
            }

            if (!expected.IsEmpty)
            {
                throw InvalidQuery();
            }
        }

        if (ordinal != values.Length)
        {
            throw InvalidQuery();
        }

        return [.. paths];
    }

    private static FrozenDictionary<string, string[]> BuildPrefixes(
        ScimSchemaRegistry registry
    ) => registry
        .Schemas
        .Select(schema => schema.Id)
        .Where(id => id.Contains(','))
        .GroupBy(id => id[..id.IndexOf(',')], StringComparer.OrdinalIgnoreCase)
        .ToFrozenDictionary(
            group => group.Key,
            group => group
                .OrderByDescending(id => id.Length)
                .ToArray(),
            StringComparer.OrdinalIgnoreCase);

    private static void AddPaths(
        ReadOnlySpan<char> remaining,
        FrozenDictionary<string, string[]> prefixes,
        List<string> paths
    )
    {
        var lookup = prefixes.GetAlternateLookup<ReadOnlySpan<char>>();
        while (true)
        {
            remaining = remaining.TrimStart();
            var comma = remaining.IndexOf(',');
            if (comma < 0)
            {
                paths.Add(
                    remaining
                        .TrimEnd()
                        .ToString());

                return;
            }

            if (lookup.TryGetValue(remaining[..comma], out var candidates))
            {
                foreach (var schema in candidates)
                {
                    if (remaining.Length <= schema.Length
                        || remaining[schema.Length] != ':'
                        || !remaining.StartsWith(schema, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var separator = remaining[(schema.Length + 1)..]
                        .IndexOf(',');

                    if (separator < 0)
                    {
                        paths.Add(
                            remaining
                                .TrimEnd()
                                .ToString());

                        return;
                    }

                    comma = schema.Length + 1 + separator;
                    break;
                }
            }

            paths.Add(
                remaining[..comma]
                    .TrimEnd()
                    .ToString());

            remaining = remaining[(comma + 1)..];
        }
    }

    private static ScimProtocolException InvalidQuery() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidPath,
        "The projection query is inconsistent.");
}
