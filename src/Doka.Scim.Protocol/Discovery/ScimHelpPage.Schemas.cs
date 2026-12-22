namespace Doka.Scim.Protocol.Discovery;

internal static partial class ScimHelpPage
{
    private static void ResourceTypes(
        StringBuilder html,
        IEnumerable<JsonObject> types
    )
    {
        html.Append("<h2>Resource types</h2>\n<table>\n");
        html.Append("<tr><th>Name</th><th>Endpoint</th><th>Schema</th><th>Extensions</th><th>Description</th></tr>\n");
        foreach (var type in types)
        {
            var extensions = type[ScimAttributeNames.SchemaExtensions] is JsonArray list
                ? list
                    .OfType<JsonObject>()
                    .Select(extension => Text(extension, ScimAttributeNames.Schema)
                        + (IsTrue(extension, ScimAttributeNames.Required)
                            ? " (required)"
                            : " (optional)"))
                    .ToArray()
                : [];

            Cells(
                html,
                Text(type, ScimAttributeNames.Name),
                Text(type, ScimAttributeNames.Endpoint),
                Text(type, ScimAttributeNames.Schema),
                string.Join(", ", extensions),
                Text(type, ScimAttributeNames.Description));
        }

        html.Append("</table>\n");
    }

    private static void Schemas(
        StringBuilder html,
        IEnumerable<JsonObject> schemas
    )
    {
        html.Append("<h2>Schemas</h2>\n");
        html.Append("<p>Uniqueness <code>server</code> means unique within this service provider, ");
        html.Append("<code>global</code> unique across all service providers.</p>\n");
        foreach (var schema in schemas)
        {
            html.Append("<h3>");
            Encode(html, Text(schema, ScimAttributeNames.Name) ?? Text(schema, ScimAttributeNames.Id) ?? string.Empty);
            html.Append("</h3>\n<p><code>");
            Encode(html, Text(schema, ScimAttributeNames.Id) ?? string.Empty);
            html.Append("</code></p>\n");
            if (Text(schema, ScimAttributeNames.Description) is { } description)
            {
                html.Append("<p>");
                Encode(html, description);
                html.Append("</p>\n");
            }

            html.Append("<table>\n<tr><th>Attribute</th><th>Type</th><th>Multi-valued</th><th>Required</th>");
            html.Append("<th>Case exact</th><th>Mutability</th><th>Returned</th><th>Uniqueness</th>");
            html.Append("<th>Canonical values</th><th>Reference types</th><th>Description</th></tr>\n");
            Attributes(html, schema, string.Empty);
            html.Append("</table>\n");
        }
    }

    private static void Attributes(
        StringBuilder html,
        JsonObject owner,
        string prefix
    )
    {
        if (owner[prefix.Length == 0
                ? ScimAttributeNames.Attributes
                : ScimAttributeNames.SubAttributes] is not JsonArray attributes)
        {
            return;
        }

        foreach (var attribute in attributes.OfType<JsonObject>())
        {
            var path = prefix + Text(attribute, ScimAttributeNames.Name);
            Cells(
                html,
                path,
                Text(attribute, ScimAttributeNames.Type),
                Flag(attribute, ScimAttributeNames.MultiValued),
                Flag(attribute, ScimAttributeNames.Required),
                Flag(attribute, ScimAttributeNames.CaseExact),
                Text(attribute, ScimAttributeNames.Mutability),
                Text(attribute, ScimAttributeNames.Returned),
                Text(attribute, ScimAttributeNames.Uniqueness),
                Values(attribute, ScimAttributeNames.CanonicalValues),
                Values(attribute, ScimAttributeNames.ReferenceTypes),
                Text(attribute, ScimAttributeNames.Description));

            Attributes(html, attribute, path + ".");
        }
    }

    private static string? Flag(
        JsonObject attribute,
        string name
    ) => attribute.ContainsKey(name)
        ? IsTrue(attribute, name)
            ? "yes"
            : "no"
        : null;

    private static string? Values(
        JsonObject attribute,
        string name
    ) => attribute[name] is JsonArray { Count: > 0 } values
        ? string.Join(
            ", ",
            values
                .Select(value => value?.GetValueKind() == JsonValueKind.String
                    ? value.GetValue<string>()
                    : null)
                .OfType<string>())
        : null;

    private static void Cells(
        StringBuilder html,
        params string?[] cells
    )
    {
        html.Append("<tr>");
        foreach (var cell in cells)
        {
            html.Append("<td>");
            Encode(html, cell ?? string.Empty);
            html.Append("</td>");
        }

        html.Append("</tr>\n");
    }
}
