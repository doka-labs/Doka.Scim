namespace Doka.Scim;

/// <summary>Defines the attributes identified by a SCIM schema URI.</summary>
[PublicAPI]
public sealed class ScimSchemaDefinition
{
    private readonly ScimAttributeScope _attributes;
    private ScimSchemaDefinition? _resourceBase;

    /// <summary>Registers a schema and its declared attributes.</summary>
    public ScimSchemaDefinition(
        string id,
        string? name,
        IEnumerable<ScimAttributeDefinition> attributes,
        string? description = null
    )
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!Uri.IsWellFormedUriString(id, UriKind.Absolute))
        {
            throw new ArgumentException("Expected an absolute schema URI.", nameof(id));
        }

        ArgumentNullException.ThrowIfNull(attributes);
        _attributes = new ScimAttributeScope(attributes, false);
        foreach (var attribute in _attributes.Values)
        {
            foreach (var child in attribute.SubAttributes.Where(child => child.Type == ScimAttributeType.Complex))
            {
                // WHY: RFC 7643 section 7 describes subAttributes using the same metadata structure as attributes.
                if (id != ScimSchemaUris.Schema
                    || attribute.Name != ScimAttributeNames.Attributes
                    || child.Name != ScimAttributeNames.SubAttributes
                    || child.SubAttributes.Any(descriptor => descriptor.Type == ScimAttributeType.Complex))
                {
                    throw new ArgumentException("Resource sub-attributes must be simple.", nameof(attributes));
                }
            }
        }

        Id = id;
        Name = name;
        Description = description;
    }

    /// <summary>Gets the canonical schema URI.</summary>
    public string Id { get; }

    /// <summary>Gets the human-readable schema name when applicable.</summary>
    public string? Name { get; }

    /// <summary>Gets the human-readable schema description when applicable.</summary>
    public string? Description { get; }

    /// <summary>Gets the attributes in registration order.</summary>
    public ImmutableArray<ScimAttributeDefinition> Attributes => _attributes.Values;

    /// <summary>
    ///     Gets the base-resource view, applying RFC 7643 common characteristics over legacy declarations.
    /// </summary>
    public ScimSchemaDefinition AsResourceBase()
    {
        if (Volatile.Read(ref _resourceBase) is { } cached)
        {
            return cached;
        }

        var active = Attributes
            .Select(field => ScimCoreAttributes.Common.TryGet(field.Name, out var common)
                ? common
                : field)
            .ToImmutableArray();

        var result = active.SequenceEqual(Attributes)
            ? this
            : new ScimSchemaDefinition(Id, Name, active, Description);

        return Interlocked.CompareExchange(ref _resourceBase, result, null) ?? result;
    }

    /// <summary>Resolves an unqualified local name in the top-level schema scope.</summary>
    public bool TryGetAttribute(
        string? name,
        [NotNullWhen(true)] out ScimAttributeDefinition? attribute
    ) => _attributes.TryGet(name, out attribute);
}
