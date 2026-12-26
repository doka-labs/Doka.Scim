namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSearchFields
{
    /// <summary>
    ///     Resolves the stored field of a path. The result is null when the request may not read the field.
    /// </summary>
    internal static ScimSearchField? Resolve(
        ScimIdentitySearchRequest request,
        ScimFilterPath path
    )
    {
        var type = request.ResourceType;
        var schema = path.ResolveSchema(type)
                ?.Id
            ?? throw Unsupported();

        if (!type.TryResolveAttribute(schema, path.Attribute, null, out var parent)
            || !type.TryResolveAttribute(schema, path.Attribute, path.SubAttribute, out var leaf))
        {
            throw Unsupported();
        }

        var canonical = path.SubAttribute is null
            ? parent.Name
            : parent.Name + "." + leaf.Name;

        if (!(request.CanReadSchema?.Invoke(schema) ?? schema == type.BaseSchema.Id)
            || !request.CanReadField(schema, parent.Name)
            || !request.CanReadField(schema, canonical))
        {
            return null;
        }

        if (!schema.Equals(type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw Unsupported();
        }

        return canonical switch
        {
            ScimAttributeNames.Id => ScimSearchField.Id, ScimAttributeNames.ExternalId => ScimSearchField.ExternalId,
            ScimAttributeNames.DisplayName => ScimSearchField.DisplayName,
            ScimAttributeNames.UserName => ScimSearchField.UserName,
            ScimAttributeNames.Active => ScimSearchField.Active,
            ScimAttributePaths.MetaCreated => ScimSearchField.Created,
            ScimAttributePaths.MetaLastModified => ScimSearchField.Modified,
            ScimAttributeNames.Password => throw ScimPasswordCandidates.Unsupported(),
            _ => throw Unsupported(),
        };
    }

    internal static ScimFilterPath SortPath(
        string? text
    ) => ScimFilterParser.TryParsePath(text ?? ScimAttributeNames.Id, out var path)
        ? path
        : throw Unsupported();

    internal static ScimProtocolException Denied() => new(
        ScimHttpStatusCodes.Forbidden,
        null,
        "The search is outside the authorized field scope.");

    internal static ScimProtocolException Unsupported() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidFilter,
        "The search path is unavailable for this resource type.");
}
