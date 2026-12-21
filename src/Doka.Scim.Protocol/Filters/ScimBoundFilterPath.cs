namespace Doka.Scim.Protocol.Filters;

internal sealed record ScimBoundFilterPath(
    string? SchemaId,
    string? Container,
    string[] Components,
    ScimAttributeDefinition Attribute,
    bool VersionComparable
)
{
    internal ScimBoundFilterPath WithChild(
        ScimAttributeDefinition child
    ) => new(
        SchemaId,
        Container,
        [.. Components, child.Name],
        child,
        Attribute.MultiValued && child.Name == ScimAttributeNames.Ref);

    internal IEnumerable<JsonElement> Values(
        JsonElement subject
    )
    {
        if (Container is not null
            && !TryRead(subject, Container, out subject))
        {
            return [];
        }

        IEnumerable<JsonElement> values = [subject];
        foreach (var component in Components)
        {
            values = SelectChildren(values, component);
        }

        return values;
    }

    private static IEnumerable<JsonElement> SelectChildren(
        IEnumerable<JsonElement> parents,
        string name
    )
    {
        foreach (var parent in parents)
        {
            if (!TryRead(parent, name, out var value)
                || ScimScalarComparison.IsUnassigned(value))
            {
                continue;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                yield return value;
                continue;
            }

            foreach (var element in value.EnumerateArray())
            {
                if (!ScimScalarComparison.IsUnassigned(element))
                {
                    yield return element;
                }
            }
        }
    }

    private static bool TryRead(
        JsonElement parent,
        string name,
        out JsonElement value
    )
    {
        if (parent.ValueKind == JsonValueKind.Object)
        {
            return parent.TryGetProperty(name, out value);
        }

        value = default;

        return false;
    }
}
