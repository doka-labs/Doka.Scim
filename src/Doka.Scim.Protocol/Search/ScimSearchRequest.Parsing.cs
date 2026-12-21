namespace Doka.Scim.Protocol.Search;

public sealed partial class ScimSearchRequest
{
    private static ScimSearchRequest ParseCore(
        IEnumerable<KeyValuePair<string, string>> query,
        ReadOnlyMemory<byte>? body,
        ScimSearchOptions? options,
        int maxDepth,
        bool deferCount,
        Func<string, string[], string[]>? readProjection = null
    )
    {
        ArgumentNullException.ThrowIfNull(query);
        options ??= new ScimSearchOptions();
        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var bodyOrigins = new SortedDictionary<string, string[]?>(StringComparer.Ordinal);
        var duplicates = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
        var originalQuery = new Dictionary<string, string[]>(StringComparer.Ordinal);
        ReadQuery(
            query,
            body.HasValue,
            options,
            readProjection,
            fields,
            duplicates,
            originalQuery);

        var invalidCountType = false;
        ScimFilter? overriddenUriFilter = null;
        if (body.HasValue)
        {
            (invalidCountType, overriddenUriFilter) = ReadBody(
                body.Value,
                maxDepth,
                options,
                fields,
                bodyOrigins,
                originalQuery);
        }

        return new ScimSearchRequest(
            fields,
            options,
            bodyOrigins,
            duplicates,
            invalidCountType,
            deferCount,
            overriddenUriFilter);
    }

    private static void ReadQuery(
        IEnumerable<KeyValuePair<string, string>> query,
        bool hasBody,
        ScimSearchOptions options,
        Func<string, string[], string[]>? readProjection,
        Dictionary<string, string[]> fields,
        SortedDictionary<string, string[]> duplicates,
        Dictionary<string, string[]> originalQuery
    )
    {
        foreach (var group in query.GroupBy(
            pair => s_names.TryGetValue(pair.Key, out var canonical)
                ? canonical
                : "?" + pair.Key,
            StringComparer.Ordinal))
        {
            var name = group.Key;
            var values = group
                .Select(pair => pair.Value)
                .ToArray();

            if (name[0] == '?')
            {
                fields[name] = values;

                continue;
            }

            if (hasBody)
            {
                originalQuery.Add(name, values);
            }

            if (IsList(name))
            {
                fields[name] = readProjection?.Invoke(name, values) ?? SplitProjection(values);
                continue;
            }

            if (values.Length > 1
                && (!options.AllowIdenticalDuplicates || values.Any(value => value != values[0])))
            {
                throw Error("Repeated single-valued query parameter.");
            }

            if (values.Length > 1)
            {
                duplicates[name] = name is ScimMessageMembers.Cursor or ScimMessageMembers.Count
                    ? [values.Length.ToString(CultureInfo.InvariantCulture)]
                    : values;
            }

            fields[name] = [values[0]];
        }
    }

    private static (bool InvalidCountType, ScimFilter? OverriddenUriFilter) ReadBody(
        ReadOnlyMemory<byte> body,
        int maxDepth,
        ScimSearchOptions options,
        Dictionary<string, string[]> fields,
        SortedDictionary<string, string[]?> bodyOrigins,
        Dictionary<string, string[]> originalQuery
    )
    {
        using var document = ScimJsonInput.Read(body, maxDepth);
        var element = document.RootElement;
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw SyntaxError("Expected a SCIM SearchRequest.");
        }

        var invalidCountType = false;
        ScimFilter? overriddenUriFilter = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                throw ScimJsonInput.Duplicate();
            }

            if (string.Equals(property.Name, ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase))
            {
                ValidateSchemas(property.Value);
                continue;
            }

            if (!s_names.TryGetValue(property.Name, out var name))
            {
                continue;
            }

            if (fields.TryGetValue(name, out var urlValues)
                && !options.BodyPrecedenceFields.Contains(name))
            {
                throw Error("The same search field occurs in the URL and request body.");
            }

            if (urlValues is not null)
            {
                invalidCountType |= name == ScimMessageMembers.Count && !TryInteger(urlValues[0], out _);
                overriddenUriFilter = ValidateShadowedUrlValue(name, urlValues[0], options) ?? overriddenUriFilter;
            }

            invalidCountType |= ReadBodyValue(name, property.Value, urlValues, fields);
            if (name != ScimMessageMembers.Cursor
                || urlValues is not null)
            {
                bodyOrigins.Add(name, originalQuery.GetValueOrDefault(name));
            }
        }

        if (!seen.Contains(ScimAttributeNames.Schemas))
        {
            throw SyntaxError("Missing SearchRequest schema.");
        }

        return (invalidCountType, overriddenUriFilter);
    }

    private static void ValidateSchemas(
        JsonElement value
    )
    {
        if (value.ValueKind != JsonValueKind.Array
            || value.GetArrayLength() != 1
            || value[0].ValueKind != JsonValueKind.String
            || !ScimUrnEquivalence.AreEquivalent(
                value[0]
                    .GetString(),
                ScimMessageUris.SearchRequest))
        {
            throw SyntaxError("Invalid SearchRequest schema.");
        }
    }

    // WHY: RFC 7644 section 3.12 names invalidSyntax for a POST search body whose structure or request schema is
    // invalid, as the PATCH and Bulk envelopes already answer.
    // https://www.rfc-editor.org/rfc/rfc7644#section-3.12
    private static ScimProtocolException SyntaxError(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, ScimErrorKeywords.InvalidSyntax, detail);

    /// <summary>Validates a URL value that the body replaces, and parses a replaced URL filter.</summary>
    /// <returns>The parsed filter for a replaced URL filter; otherwise null.</returns>
    private static ScimFilter? ValidateShadowedUrlValue(
        string name,
        string urlValue,
        ScimSearchOptions options
    )
    {
        switch (name)
        {
            case ScimMessageMembers.Cursor: ValidateCursor(urlValue); break;
            case ScimMessageMembers.StartIndex: _ = Integer(urlValue); break;
            case ScimMessageMembers.SortOrder: _ = ParseDescending(urlValue); break;
            case ScimMessageMembers.SortBy when !ScimFilterParser.TryParsePath(urlValue, out _):
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidFilter,
                    "The search path is invalid.");
            case ScimMessageMembers.Filter: return ParseFilter(urlValue, options.FilterLimits);
        }

        return null;
    }

    /// <summary>Stores one body field value.</summary>
    /// <returns>True when the body supplies a count that is not a JSON number.</returns>
    private static bool ReadBodyValue(
        string name,
        JsonElement value,
        string[]? urlValues,
        Dictionary<string, string[]> fields
    )
    {
        if (IsList(name)
            && value.ValueKind == JsonValueKind.Array)
        {
            var paths = value
                .EnumerateArray()
                .Select(ReadString)
                .ToArray();

            if (urlValues is not null
                && !urlValues
                    .ToHashSet(StringComparer.Ordinal)
                    .SetEquals(paths))
            {
                throw Error("The URL and body specify different attribute projections.");
            }

            fields[name] = paths;
        }
        else if (name == ScimMessageMembers.Count
            && value.ValueKind != JsonValueKind.Number)
        {
            fields[name] = [string.Empty];
            return true;
        }
        else if (name is ScimMessageMembers.Count or ScimMessageMembers.StartIndex
            && value.ValueKind == JsonValueKind.Number)
        {
            fields[name] = [value.GetRawText()];
        }
        else if (!IsList(name)
            && name is not (ScimMessageMembers.Count or ScimMessageMembers.StartIndex))
        {
            fields[name] = [ReadString(value)];
        }
        else
        {
            throw SyntaxError("Invalid SearchRequest field type.");
        }

        return false;
    }
}
