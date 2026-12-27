namespace Doka.Scim.Protocol.Channels;

/// <summary>
///     The SCIM attribute through which a channel without SCIM ids resolves the customer key of its records.
/// </summary>
/// <remarks>The key resolves through the normal search with <c>eq</c> on this attribute.</remarks>
internal sealed class ScimChannelKey
{
    private ScimChannelKey(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition attribute,
        ScimAttributeDefinition? child,
        string path
    )
    {
        Schema = schema;
        Attribute = attribute;
        Child = child;
        Path = path;
    }

    /// <summary>Gets the schema of the key attribute.</summary>
    private ScimSchemaDefinition Schema { get; }

    /// <summary>Gets the key attribute, or the parent of the key sub-attribute.</summary>
    private ScimAttributeDefinition Attribute { get; }

    /// <summary>Gets the key sub-attribute, or null when the key is no sub-attribute.</summary>
    private ScimAttributeDefinition? Child { get; }

    /// <summary>Gets the SCIM attribute path of the key, qualified by its schema when that is an extension.</summary>
    internal string Path { get; }

    /// <summary>Gets the schema URI and the attribute path of the key within that schema.</summary>
    internal (string SchemaId, string Path) Field => (Schema.Id, Child is null
        ? Attribute.Name
        : Attribute.Name + "." + Child.Name);

    /// <summary>Gets whether the key is the <c>externalId</c> of the resource.</summary>
    internal bool IsExternalId(
        ScimResourceTypeDefinition type
    ) => Schema == type.BaseSchema
        && Child is null
        && string.Equals(Attribute.Name, ScimAttributeNames.ExternalId, StringComparison.OrdinalIgnoreCase);

    /// <summary>Resolves a key attribute, which must be a readable and writable single-valued text attribute.</summary>
    /// <exception cref="ArgumentException">The attribute does not qualify as a key.</exception>
    internal static ScimChannelKey Resolve(
        ScimResourceTypeDefinition type,
        ScimFilterPath attribute,
        string parameterName
    )
    {
        if (attribute.ResolveSchema(type) is not { } schema
            || !type.TryResolveAttribute(schema.Id, attribute.Attribute, null, out var parent)
            || !type.TryResolveAttribute(schema.Id, attribute.Attribute, attribute.SubAttribute, out var key)
            || parent.MultiValued
            || key.MultiValued
            || key.Type != ScimAttributeType.Text
            || parent.Mutability is ScimMutability.ReadOnly or ScimMutability.WriteOnly
            || key.Mutability is ScimMutability.ReadOnly or ScimMutability.WriteOnly)
        {
            throw new ArgumentException(
                "A key needs a readable and writable single-valued text attribute of the resource type.",
                parameterName);
        }

        var child = key == parent
            ? null
            : key;

        var path = (schema == type.BaseSchema
                ? string.Empty
                : schema.Id + ":")
            + parent.Name
            + (child is null
                ? string.Empty
                : "." + child.Name);

        return new ScimChannelKey(schema, parent, child, path);
    }

    /// <summary>
    ///     Gets whether a schema, or a field of a schema in the form of a grant, belongs to the key attribute: its
    ///     schema, the key attribute or, for a key sub-attribute, its parent.
    /// </summary>
    internal bool Names(
        string schemaId,
        string? field
    ) => string.Equals(schemaId, Schema.Id, StringComparison.OrdinalIgnoreCase)
        && (field is null
            || string.Equals(field, Attribute.Name, StringComparison.OrdinalIgnoreCase)
            || (Child is { } child
                && string.Equals(field, Attribute.Name + "." + child.Name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    ///     Gets the text two keys share when the key search takes them for the same key: the prepared name for the
    /// <c>userName</c>, and otherwise the text by the case rule of the attribute.
    /// </summary>
    internal string ComparisonKey(
        string value,
        IScimUserNamePreparation names
    )
    {
        var field = Child ?? Attribute;

        return ScimScalarComparison.IsUserName(field) && names.TryGetComparisonKey(value, out var prepared)
            ? prepared
            : ScimStringComparison.GetKey(value, field.CaseExact == true);
    }

    /// <summary>Builds the filter that selects the resources with the key.</summary>
    internal string Filter(
        string key
    ) => Path + " eq " + JsonSerializer.Serialize(key);

    /// <summary>Sets the key on a SCIM resource that is being created.</summary>
    internal void Set(
        JsonObject resource,
        ScimResourceTypeDefinition type,
        string key
    )
    {
        var container = resource;
        if (Schema != type.BaseSchema)
        {
            var schemas = resource[ScimAttributeNames.Schemas]
                ?.AsArray();

            if (schemas?.All(schema => schema?.GetValue<string>() != Schema.Id) == true)
            {
                schemas.Add(Schema.Id);
            }

            container = resource[Schema.Id] as JsonObject ?? new JsonObject();
            resource[Schema.Id] = container;
        }

        if (Child is { } child)
        {
            var parent = container[Attribute.Name] as JsonObject ?? new JsonObject();
            container[Attribute.Name] = parent;
            parent[child.Name] = key;
        }
        else
        {
            container[Attribute.Name] = key;
        }
    }

    /// <summary>Reads the key of a SCIM resource, or null when it has no text key.</summary>
    internal string? Read(
        JsonObject resource,
        ScimResourceTypeDefinition type
    )
    {
        var container = Schema == type.BaseSchema
            ? resource
            : resource.MemberIgnoringCase(Schema.Id) as JsonObject;

        var value = container.MemberIgnoringCase(Attribute.Name);
        if (Child is { } child)
        {
            value = (value as JsonObject).MemberIgnoringCase(child.Name);
        }

        return value?.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : null;
    }
}
