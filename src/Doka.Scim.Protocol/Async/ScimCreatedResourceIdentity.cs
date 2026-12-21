namespace Doka.Scim.Protocol.Async;

internal static class ScimCreatedResourceIdentity
{
    internal static bool Matches(
        JsonObject resource,
        string? subjectId
    ) => MatchesSubject(
        ReadAssignedId(resource.Select(item => item.Key), name => JsonSerializer.SerializeToElement(resource[name])),
        subjectId);

    internal static bool Matches(
        JsonElement resource,
        string? subjectId
    ) => MatchesSubject(ReadAssignedId(resource), subjectId);

    internal static JsonElement ReadAssignedId(
        JsonElement resource
    ) => resource.ValueKind == JsonValueKind.Object
        ? ReadAssignedId(
            resource
                .EnumerateObject()
                .Select(member => member.Name),
            resource.GetProperty)
        : default;

    private static bool MatchesSubject(
        JsonElement id,
        string? subjectId
    ) => id.ValueKind == JsonValueKind.String && (subjectId is null || id.ValueEquals(subjectId));

    private static JsonElement ReadAssignedId(
        IEnumerable<string> names,
        Func<string, JsonElement> read
    )
    {
        string? schemasName = null;
        string? idName = null;
        foreach (var name in names)
        {
            if (string.Equals(name, ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase))
            {
                if (schemasName is not null)
                {
                    return default;
                }

                schemasName = name;
            }
            else if (string.Equals(name, ScimAttributeNames.Id, StringComparison.OrdinalIgnoreCase))
            {
                if (idName is not null)
                {
                    return default;
                }

                idName = name;
            }
        }

        if (schemasName is null
            || idName is null)
        {
            return default;
        }

        if (!ScimFullChangeData.ValidSchemas(read(schemasName), patch: false))
        {
            return default;
        }

        var id = read(idName);

        return id.ValueKind == JsonValueKind.String && ScimResourceIdentifier.IsResourceId(id.GetString())
            ? id
            : default;
    }
}
