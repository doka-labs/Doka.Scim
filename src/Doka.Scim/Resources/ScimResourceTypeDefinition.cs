namespace Doka.Scim;

/// <summary>Resolves common, base and extension attributes within one provisionable resource type.</summary>
[PublicAPI]
public sealed class ScimResourceTypeDefinition
{
    private readonly FrozenDictionary<string, ScimSchemaDefinition> _extensions;

    /// <summary>Declares the base schema, service-relative endpoint and permitted extensions.</summary>
    public ScimResourceTypeDefinition(
        string name,
        string endpoint,
        ScimSchemaDefinition baseSchema,
        IEnumerable<ScimSchemaExtension>? extensions = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        ArgumentNullException.ThrowIfNull(baseSchema);
        if (!ScimReferenceUri.TryParse(endpoint, out var reference)
            || reference.IsAbsoluteUri
            || endpoint.StartsWith("//", StringComparison.Ordinal)
            || endpoint.Contains('\\')
            || endpoint.Contains('?')
            || endpoint.Contains('#'))
        {
            throw new ArgumentException("Expected a resource path relative to the service.", nameof(endpoint));
        }

        if (!ScimDeviceSchemaIndex.IsResourceBaseAllowed(baseSchema.Id))
        {
            throw new ArgumentException(
                "A registered Device extension or BLE pairing method cannot be a resource base.",
                nameof(baseSchema));
        }

        Name = name;
        Id = name;
        Endpoint = endpoint;
        EndpointComparisonPath = ScimReferenceUri.NormalizePathEscapes(endpoint);
        BaseSchema = baseSchema.AsResourceBase();
        Extensions = extensions is null
            ? []
            : [.. extensions];

        var index = new Dictionary<string, ScimSchemaDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var extension in Extensions)
        {
            ArgumentNullException.ThrowIfNull(extension);
            ArgumentNullException.ThrowIfNull(extension.Schema);
            if (string.Equals(extension.Schema.Id, baseSchema.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The base schema cannot also be an extension.", nameof(extensions));
            }

            if (!ScimDeviceSchemaIndex.IsResourceExtensionAllowed(baseSchema.Id, extension.Schema.Id))
            {
                throw new ArgumentException(
                    "A registered Device schema must be declared in its Device or BLE context.",
                    nameof(extensions));
            }

            index.Add(extension.Schema.Id, extension.Schema);
        }

        _extensions = index.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets the resource type name used in metadata.</summary>
    public string Name { get; }

    /// <summary>Gets the stable identifier of the discovery document. Defaults to the resource type name.</summary>
    public string Id { get; init; }

    /// <summary>Gets the resource type's optional human-readable description.</summary>
    public string? Description { get; init; }

    /// <summary>Gets the endpoint relative to the configured service base.</summary>
    public string Endpoint { get; }

    internal string EndpointComparisonPath { get; }

    /// <summary>Gets the base schema defining resource-specific attributes.</summary>
    public ScimSchemaDefinition BaseSchema { get; }

    /// <summary>Gets the extensions registered for this resource type.</summary>
    public ImmutableArray<ScimSchemaExtension> Extensions { get; }

    internal ScimSchemaDefinition? FindExtension(
        string? uri
    ) => uri is not null && _extensions.TryGetValue(uri, out var extension)
        ? extension
        : null;

    internal ScimSchemaDefinition? FindExtensionObject(
        string? name
    ) => FindExtension(name) is { } extension && ScimUrnEquivalence.AreEquivalent(extension.Id, name)
        ? extension
        : null;

    /// <summary>Resolves a path in the base or expressly qualified extension schema.</summary>
    public bool TryResolveAttribute(
        string? schemaId,
        string name,
        string? subAttribute,
        [NotNullWhen(true)] out ScimAttributeDefinition? attribute
    )
    {
        ArgumentNullException.ThrowIfNull(name);
        attribute = null;
        ScimAttributeDefinition? parent;
        if (schemaId is null
            || string.Equals(schemaId, BaseSchema.Id, StringComparison.OrdinalIgnoreCase))
        {
            if (!ScimCoreAttributes.Common.TryGet(name, out parent)
                && !BaseSchema.TryGetAttribute(name, out parent))
            {
                return false;
            }
        }
        else if (!_extensions.TryGetValue(schemaId, out var extension)
            || !extension.TryGetAttribute(name, out parent))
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
