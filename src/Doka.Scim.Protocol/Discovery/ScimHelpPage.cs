namespace Doka.Scim.Protocol.Discovery;

/// <summary>Renders the help page from the discovery documents and host sections of one caller.</summary>
/// <remarks>
///     WHY: Every value comes from the caller's discovery documents or the host, so each one is encoded; the page
///     carries no script, style or form.
/// </remarks>
internal static partial class ScimHelpPage
{
    private static readonly HtmlEncoder s_encoder = HtmlEncoder.Default;

    /// <summary>Renders the complete HTML document.</summary>
    internal static string Render(
        ScimHelpData data
    )
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
        html.Append("<title>SCIM service help</title>\n</head>\n<body>\n<h1>SCIM service help</h1>\n");
        if (ServiceRoot(data) is { } root)
        {
            html.Append("<p>Service root: <code>");
            Encode(html, root);
            html.Append("</code></p>\n");
        }

        if (data.SignInRequired)
        {
            html.Append("<p>Sign in to see the resource types and schemas available to your connection.</p>\n");
        }

        foreach (var section in data.Sections)
        {
            HostSection(html, section);
        }

        if (data.Configuration is { } configuration)
        {
            Authentication(html, configuration);
            Capabilities(html, configuration);
        }

        if (data.ResourceTypes is { } types)
        {
            ResourceTypes(html, Resources(types));
        }

        if (data.Schemas is { } schemas)
        {
            Schemas(html, Resources(schemas));
        }

        Rules(html, data.Channel);
        html.Append("</body>\n</html>\n");

        return html.ToString();
    }

    // WHY: The service root is shown only where a document the caller may read discloses a location below it.
    private static string? ServiceRoot(
        ScimHelpData data
    )
    {
        const string configuration = "/ServiceProviderConfig";
        if (Text(data.Configuration?[ScimAttributeNames.Meta], ScimAttributeNames.Location) is { } location
            && location.EndsWith(configuration, StringComparison.Ordinal))
        {
            return location[..^configuration.Length];
        }

        return null;
    }

    private static void HostSection(
        StringBuilder html,
        ScimHelpSection section
    )
    {
        html.Append("<h2>");
        Encode(html, section.Title);
        html.Append("</h2>\n");
        var paragraphs = section
            .Text
            .ReplaceLineEndings("\n")
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var paragraph in paragraphs)
        {
            html.Append("<p>");
            Encode(html, paragraph);
            html.Append("</p>\n");
        }
    }

    private static void Authentication(
        StringBuilder html,
        JsonObject configuration
    )
    {
        if (configuration[ScimAttributeNames.AuthenticationSchemes] is not JsonArray { Count: > 0 } schemes)
        {
            return;
        }

        html.Append("<h2>Authentication</h2>\n<ul>\n");
        foreach (var scheme in schemes.OfType<JsonObject>())
        {
            html.Append("<li>");
            Encode(html, Text(scheme, ScimAttributeNames.Name) ?? string.Empty);
            html.Append(" (<code>");
            Encode(html, Text(scheme, ScimAttributeNames.Type) ?? string.Empty);
            html.Append("</code>)");
            if (IsTrue(scheme, ScimAttributeNames.Primary))
            {
                html.Append(", preferred");
            }

            html.Append(": ");
            Encode(html, Text(scheme, ScimAttributeNames.Description) ?? string.Empty);
            Link(html, Text(scheme, ScimAttributeNames.SpecUri), "specification");
            Link(html, Text(scheme, ScimAttributeNames.DocumentationUri), "documentation");
            html.Append("</li>\n");
        }

        html.Append("</ul>\n");
    }

    private static IEnumerable<JsonObject> Resources(
        JsonObject list
    ) => list[ScimMessageMembers.Resources] is JsonArray resources
        ? resources.OfType<JsonObject>()
        : [];

    private static void Link(
        StringBuilder html,
        string? target,
        string label
    )
    {
        // WHY: Only an absolute HTTP or HTTPS target becomes a link; anything else could run in the reader's browser.
        if (target is null
            || !Uri.TryCreate(target, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return;
        }

        html.Append(", <a href=\"");
        Encode(html, uri.AbsoluteUri);
        html.Append("\">");
        html.Append(label);
        html.Append("</a>");
    }

    private static void Encode(
        StringBuilder html,
        string value
    ) => html.Append(s_encoder.Encode(value));

    private static string? Text(
        JsonNode? node,
        string name
    ) => node is JsonObject owner && owner[name] is JsonValue value && value.GetValueKind() == JsonValueKind.String
        ? value.GetValue<string>()
        : null;

    private static bool IsTrue(
        JsonNode? node,
        string name
    ) => node is JsonObject owner
        && owner[name]
            ?.GetValueKind()
        == JsonValueKind.True;

    private static string? Number(
        JsonNode? node,
        string name
    ) => node is JsonObject owner && owner[name] is JsonValue value && value.GetValueKind() == JsonValueKind.Number
        ? value.ToJsonString()
        : null;
}
