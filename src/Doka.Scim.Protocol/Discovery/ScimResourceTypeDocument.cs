namespace Doka.Scim.Protocol.Discovery;

/// <summary>Produces an authorized SCIM ResourceType description, preserving extension requiredness.</summary>
[PublicAPI]
public static class ScimResourceTypeDocument
{
    /// <summary>
    ///     Returns the description if its mandatory fields and required schema associations may be disclosed.
    /// </summary>
    public static JsonObject? Create(
        ScimResourceTypeDefinition type,
        Uri location,
        Func<ScimSchemaDefinition, bool> canReadSchema,
        Func<string, bool> canReadMetadata
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(canReadSchema);
        ArgumentNullException.ThrowIfNull(canReadMetadata);

        if (!canReadSchema(type.BaseSchema)
            || !canReadMetadata(ScimAttributeNames.Schemas)
            || !canReadMetadata(ScimAttributeNames.Name)
            || !canReadMetadata(ScimAttributeNames.Endpoint)
            || !canReadMetadata(ScimAttributeNames.Schema))
        {
            return null;
        }

        var canDescribeExtension = canReadMetadata(ScimAttributeNames.SchemaExtensions)
            && canReadMetadata(ScimAttributePaths.SchemaExtensionsSchema)
            && canReadMetadata(ScimAttributePaths.SchemaExtensionsRequired);

        JsonArray extensions = [];
        foreach (var extension in type.Extensions)
        {
            if (canDescribeExtension && canReadSchema(extension.Schema))
            {
                extensions.Add(
                    new JsonObject
                    {
                        [ScimAttributeNames.Schema] = extension.Schema.Id,
                        [ScimAttributeNames.Required] = extension.Required,
                    });
            }
            else if (extension.Required)
            {
                return null;
            }
        }

        JsonObject document = new()
        {
            [ScimAttributeNames.Schemas] = new JsonArray(ScimSchemaUris.ResourceType),
            [ScimAttributeNames.Name] = type.Name,
            [ScimAttributeNames.Endpoint] = type.Endpoint,
            [ScimAttributeNames.Schema] = type.BaseSchema.Id,
        };

        if (type.Description is { } description
            && canReadMetadata(ScimAttributeNames.Description))
        {
            document[ScimAttributeNames.Description] = description;
        }

        if (canReadMetadata(ScimAttributeNames.Id))
        {
            document[ScimAttributeNames.Id] = type.Id;
        }

        if (canReadMetadata(ScimAttributeNames.Meta))
        {
            JsonObject meta = [];
            if (canReadMetadata(ScimAttributePaths.MetaResourceType))
            {
                meta[ScimAttributeNames.ResourceType] = "ResourceType";
            }

            if (canReadMetadata(ScimAttributePaths.MetaLocation))
            {
                meta[ScimAttributeNames.Location] = location.AbsoluteUri;
            }

            if (meta.Count != 0)
            {
                document[ScimAttributeNames.Meta] = meta;
            }
        }

        if (extensions.Count != 0)
        {
            document[ScimAttributeNames.SchemaExtensions] = extensions;
        }

        return document;
    }
}
