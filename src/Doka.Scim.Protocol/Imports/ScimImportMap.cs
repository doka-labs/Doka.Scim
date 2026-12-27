namespace Doka.Scim.Protocol.Importing;

/// <summary>Immutable mapping of one trusted adapter version to a registered User or Group schema.</summary>
[PublicAPI]
public sealed partial class ScimImportMap
{
    private readonly ImmutableArray<Binding> _fields;

    /// <summary>Checks target registrations and duplicate or overlapping field ownership up front.</summary>
    public ScimImportMap(
        ScimResourceTypeDefinition type,
        IEnumerable<ScimImportField> fields
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(fields);
        if (type.BaseSchema.Id != ScimIdentitySchemas.User.Id
            && type.BaseSchema.Id != ScimIdentitySchemas.Group.Id)
        {
            throw new ArgumentException("An import needs the SCIM User or Group base schema.", nameof(type));
        }

        Type = type;
        List<Binding> bindings = [];

        // WHY: A whole-parent mapping owns every child. A null set records that claim without allocating a set for
        // scalar fields.
        var mapped =
            new Dictionary<(ScimSchemaDefinition, ScimAttributeDefinition), HashSet<ScimAttributeDefinition>?>();

        foreach (var field in fields)
        {
            if (field is null)
            {
                throw new ArgumentException("An import mapping entry cannot be null.", nameof(fields));
            }

            var path = field.Target;
            var schema = string.Equals(path.Schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
                || path.Schema is null
                    ? type.BaseSchema
                    : type.FindExtension(path.Schema);

            if (schema is null
                || !type.TryResolveAttribute(schema.Id, path.Attribute, null, out var parent)
                || !type.TryResolveAttribute(schema.Id, path.Attribute, path.SubAttribute, out var target)
                || parent.Mutability == ScimMutability.ReadOnly
                || target.Mutability == ScimMutability.ReadOnly
                || (path.SubAttribute is not null && parent.MultiValued))
            {
                throw new ArgumentException(
                    "An import target is unknown, read-only or requires a complete array.",
                    nameof(fields));
            }

            // WHY: Group members reference resources by their SCIM id, which a source does not know; a source sync
            // resolves the members from the keys of its own rows instead.
            if (schema == type.BaseSchema
                && type.BaseSchema.Id == ScimIdentitySchemas.Group.Id
                && string.Equals(parent.Name, ScimAttributeNames.Members, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("A group import cannot map the members attribute.", nameof(fields));
            }

            if (mapped.TryGetValue((schema, parent), out var children))
            {
                if (children is null
                    || target == parent
                    || !children.Add(target))
                {
                    throw new ArgumentException("Import targets overlap.", nameof(fields));
                }
            }
            else
            {
                mapped.Add(
                    (schema, parent),
                    target == parent
                        ? null
                        : [target]);
            }

            bindings.Add(new Binding(field, schema, parent, target));
        }

        _fields = [.. bindings];
    }

    /// <summary>Gets the authorized resource type used for validation.</summary>
    public ScimResourceTypeDefinition Type { get; }

    /// <summary>Gets the customer paths of the mapped fields.</summary>
    internal IEnumerable<ImmutableArray<string>> SourcePaths => _fields.Select(binding => binding.Field.SourcePath);

    /// <summary>Gets the mapped attributes by schema URI and attribute path within that schema.</summary>
    internal IEnumerable<(string SchemaId, string Path)> Targets => _fields.Select(binding => (binding.Schema.Id,
        binding.Parent == binding.Target
            ? binding.Parent.Name
            : binding.Parent.Name + "." + binding.Target.Name));

    /// <summary>Gets whether a mapped attribute covers the field.</summary>
    internal bool Covers(
        ScimChannelField field
    ) => _fields.Any(binding => Covers(binding, field));

    /// <summary>
    ///     Gets the single-valued references whose identifier the map names without their <c>$ref</c>, by schema URI
    ///     and attribute name.
    /// </summary>
    internal IEnumerable<(string SchemaId, string Attribute)> ReferencesByValue => _fields
        .Where(binding => binding.Parent != binding.Target
            && binding.Target.Name == ScimAttributeNames.Value
            && !_fields.Any(other => other.Parent == binding.Parent && other.Target.Name == ScimAttributeNames.Ref))
        .Select(binding => (binding.Schema.Id, binding.Parent.Name));

    /// <summary>Reports whether a field of the map writes the named attribute of the base schema.</summary>
    internal bool MapsBaseAttribute(
        string attribute
    ) => _fields.Any(binding => binding.Schema == Type.BaseSchema
        && string.Equals(binding.Parent.Name, attribute, StringComparison.OrdinalIgnoreCase));

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "An import field failed its registered mapping.");

    /// <summary>A mapped field with the schema, attribute and sub-attribute it resolved to.</summary>
    internal sealed record Binding(
        ScimImportField Field,
        ScimSchemaDefinition Schema,
        ScimAttributeDefinition Parent,
        ScimAttributeDefinition Target
    );
}
