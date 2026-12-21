namespace Doka.Scim;

/// <summary>Resolves attributes against the schema specified by their path.</summary>
[PublicAPI]
public sealed class ScimSchemaRegistry
{
    private readonly FrozenDictionary<string, ScimSchemaDefinition> _schemas;

    /// <summary>Constructs an immutable registry of schemas visible in this configuration.</summary>
    public ScimSchemaRegistry(
        IEnumerable<ScimSchemaDefinition> schemas
    )
    {
        ArgumentNullException.ThrowIfNull(schemas);
        Schemas = [.. schemas];
        var index = new Dictionary<string, ScimSchemaDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var schema in Schemas)
        {
            ArgumentNullException.ThrowIfNull(schema);
            index.Add(schema.Id, schema);
        }

        _schemas = index.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets the registered schemas in registration order.</summary>
    public ImmutableArray<ScimSchemaDefinition> Schemas { get; }

    /// <summary>Resolves the schema prefix of a qualified attribute path under RFC 7644 section 3.10.</summary>
    public bool TryResolveSchemaPrefix(
        string schemaId,
        [NotNullWhen(true)] out ScimSchemaDefinition? schema
    )
    {
        ArgumentNullException.ThrowIfNull(schemaId);

        return _schemas.TryGetValue(schemaId, out schema);
    }

    /// <summary>Resolves an attribute or its immediate sub-attribute in the named schema.</summary>
    public bool TryResolveAttribute(
        string schemaId,
        string name,
        string? subAttribute,
        [NotNullWhen(true)] out ScimAttributeDefinition? attribute
    )
    {
        ArgumentNullException.ThrowIfNull(schemaId);
        ArgumentNullException.ThrowIfNull(name);
        attribute = null;
        if (!TryResolveSchemaPrefix(schemaId, out var schema)
            || !schema.TryGetAttribute(name, out var parent))
        {
            return false;
        }

        if (subAttribute is not null)
        {
            return parent.TryGetSubAttribute(subAttribute, out attribute);
        }

        attribute = parent;

        return true;
    }
}
