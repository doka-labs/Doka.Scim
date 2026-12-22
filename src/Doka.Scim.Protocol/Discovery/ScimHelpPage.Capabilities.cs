namespace Doka.Scim.Protocol.Discovery;

internal static partial class ScimHelpPage
{
    private static void Capabilities(
        StringBuilder html,
        JsonObject configuration
    )
    {
        html.Append("<h2>Capabilities</h2>\n<table>\n<tr><th>Feature</th><th>Supported</th><th>Limits</th></tr>\n");
        Feature(html, configuration, ScimAttributeNames.Patch, "PATCH", null);
        var bulk = configuration[ScimAttributeNames.Bulk];
        Feature(
            html,
            configuration,
            ScimAttributeNames.Bulk,
            "Bulk",
            Limits(
                ("operations per request", Number(bulk, ScimAttributeNames.MaxOperations)),
                ("bytes per request", Number(bulk, ScimAttributeNames.MaxPayloadSize))));

        var filter = configuration[ScimAttributeNames.Filter];
        Feature(
            html,
            configuration,
            ScimAttributeNames.Filter,
            "Filter",
            Limits(("results per page", Number(filter, ScimAttributeNames.MaxResults))));

        Feature(html, configuration, ScimAttributeNames.Sort, "Sorting", null);
        Feature(html, configuration, ScimAttributeNames.ChangePassword, "Password change", null);
        Feature(html, configuration, ScimAttributeNames.Etag, "Entity tags (ETag)", null);
        if (configuration[ScimAttributeNames.Pagination] is JsonObject pagination)
        {
            var cursor = IsTrue(pagination, ScimAttributeNames.Cursor);
            var index = IsTrue(pagination, ScimAttributeNames.Index);
            Row(
                html,
                "Pagination",
                cursor || index,
                Limits(
                    ("default method", Text(pagination, ScimAttributeNames.DefaultPaginationMethod)),
                    ("default page size", Number(pagination, ScimAttributeNames.DefaultPageSize)),
                    ("maximum page size", Number(pagination, ScimAttributeNames.MaxPageSize))));

            Row(
                html,
                "Cursor pagination",
                cursor,
                Limits(("seconds a cursor stays valid", Number(pagination, ScimAttributeNames.CursorTimeout))));

            Row(html, "Index pagination", index, null);
        }

        var events = configuration[ScimAttributeNames.SecurityEvents];
        if (Text(events, ScimAttributeNames.AsyncRequest) is { } mode)
        {
            Row(html, "Asynchronous requests", mode != ScimAsyncRequestModes.None, Limits(("mode", mode)));
        }

        if (events?[ScimAttributeNames.EventUris] is JsonArray { Count: > 0 } uris)
        {
            Row(
                html,
                "Security events",
                true,
                string.Join(
                    ", ",
                    uris
                        .Select(uri => uri?.GetValue<string>())
                        .OfType<string>()));
        }

        html.Append("</table>\n");
    }

    private static void Feature(
        StringBuilder html,
        JsonObject configuration,
        string name,
        string label,
        string? limits
    )
    {
        if (configuration[name] is JsonObject feature)
        {
            Row(html, label, IsTrue(feature, ScimAttributeNames.Supported), limits);
        }
    }

    private static void Row(
        StringBuilder html,
        string label,
        bool supported,
        string? limits
    )
    {
        html.Append("<tr><td>");
        Encode(html, label);
        html.Append(
            supported
                ? "</td><td>yes</td><td>"
                : "</td><td>no</td><td>");

        Encode(html, limits ?? string.Empty);
        html.Append("</td></tr>\n");
    }

    private static string? Limits(
        params (string Label, string? Value)[] limits
    )
    {
        var known = limits
            .Where(limit => limit.Value is not null)
            .Select(limit => limit.Label + ": " + limit.Value)
            .ToArray();

        return known.Length == 0
            ? null
            : string.Join("; ", known);
    }
}
