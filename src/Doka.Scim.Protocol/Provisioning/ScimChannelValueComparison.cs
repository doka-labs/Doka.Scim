namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Compares two values of one attribute by its characteristics, so that an equal value is recognized.
/// </summary>
internal static class ScimChannelValueComparison
{
    internal static bool Equal(
        ScimAttributeDefinition? definition,
        JsonElement left,
        JsonElement right
    )
    {
        var leftAssigned = ScimChannelFieldChanges.Assigned(left);
        if (leftAssigned != ScimChannelFieldChanges.Assigned(right))
        {
            return false;
        }

        if (!leftAssigned)
        {
            return true;
        }

        if (left.ValueKind == JsonValueKind.Array
            && right.ValueKind == JsonValueKind.Array)
        {
            return SameElements(definition, left, right);
        }

        return Item(definition, left, right);
    }

    /// <summary>
    ///     Matches the elements of two lists one to one, because the order of a SCIM list has no meaning.
    /// </summary>
    private static bool SameElements(
        ScimAttributeDefinition? definition,
        JsonElement left,
        JsonElement right
    )
    {
        if (left.GetArrayLength() != right.GetArrayLength())
        {
            return false;
        }

        var remaining = right
            .EnumerateArray()
            .ToList();

        foreach (var item in left.EnumerateArray())
        {
            var match = remaining.FindIndex(candidate => Item(definition, item, candidate));
            if (match < 0)
            {
                return false;
            }

            remaining.RemoveAt(match);
        }

        return true;
    }

    private static bool Item(
        ScimAttributeDefinition? definition,
        JsonElement left,
        JsonElement right
    )
    {
        if (definition is null
            || left.ValueKind != right.ValueKind)
        {
            return JsonElement.DeepEquals(left, right);
        }

        if (left.ValueKind == JsonValueKind.String)
        {
            return string.Equals(
                left.GetString(),
                right.GetString(),
                definition.CaseExact == false
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal);
        }

        if (left.ValueKind != JsonValueKind.Object)
        {
            return JsonElement.DeepEquals(left, right);
        }

        var names = left
            .EnumerateObject()
            .Select(member => member.Name)
            .Concat(
                right
                    .EnumerateObject()
                    .Select(member => member.Name))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return names.All(name => Equal(
            definition.TryGetSubAttribute(name, out var child)
                ? child
                : null,
            Member(left, name),
            Member(right, name)));
    }

    private static JsonElement Member(
        JsonElement value,
        string name
    ) => value.TryGetProperty(name, out var member)
        ? member
        : default;
}
