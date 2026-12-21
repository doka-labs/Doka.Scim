namespace Doka.Scim.Protocol.Projection;

/// <summary>Projects a committed resource in the caller's authorized tenant and source.</summary>
[PublicAPI]
public sealed partial class ScimResourceProjection
{
    private readonly bool _allGranted;
    private readonly HashSet<(string Schema, string Path)> _allowedFields = [];
    private readonly HashSet<string> _allowedSchemas = new(StringComparer.Ordinal);
    private readonly HashSet<string>? _exclude;

    private readonly HashSet<string>? _include;
    private readonly ScimResourceTypeDefinition _resourceType;

    private readonly HashSet<(string Schema, string Path)> _selectedFields = [];
    private readonly HashSet<string>? _supplied;

    /// <summary>Combines the host's schema and field grants with one optional client projection.</summary>
    /// <param name="resourceType">The resource type bound to this read.</param>
    /// <param name="canReadSchema">Access policy for a schema URI in the authorized source.</param>
    /// <param name="canReadField">Access policy for the canonical schema URI and local field path.</param>
    /// <param name="attributes">Explicitly selected paths.</param>
    /// <param name="excludedAttributes">Explicitly excluded paths.</param>
    /// <param name="suppliedAttributes">Paths supplied during the write when projecting its immediate response.</param>
    public ScimResourceProjection(
        ScimResourceTypeDefinition resourceType,
        Func<string, bool> canReadSchema,
        Func<string, string, bool> canReadField,
        IEnumerable<string>? attributes = null,
        IEnumerable<string>? excludedAttributes = null,
        IEnumerable<string>? suppliedAttributes = null
    ) : this(
        resourceType,
        canReadSchema,
        canReadField,
        attributes,
        excludedAttributes,
        suppliedAttributes,
        false) { }

    internal ScimResourceProjection(
        ScimResourceTypeDefinition resourceType,
        ScimProvisioningScope scope
    ) : this(
        resourceType,
        scope.CanReadSchema,
        scope.CanReadField,
        null,
        null,
        null,
        true) { }

    private ScimResourceProjection(
        ScimResourceTypeDefinition resourceType,
        Func<string, bool> canReadSchema,
        Func<string, string, bool> canReadField,
        IEnumerable<string>? attributes,
        IEnumerable<string>? excludedAttributes,
        IEnumerable<string>? suppliedAttributes,
        bool allGranted
    )
    {
        _allGranted = allGranted;
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(canReadSchema);
        ArgumentNullException.ThrowIfNull(canReadField);
        if (attributes is not null
            && excludedAttributes is not null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "Only one attribute projection can be specified.");
        }

        _resourceType = resourceType;
        var requestedParents = attributes is null && suppliedAttributes is null
            ? null
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        _include = Bind(attributes, requestedParents);
        _exclude = Bind(excludedAttributes);
        _supplied = Bind(suppliedAttributes, requestedParents);
        List<string[]> rules = [];
        var schemas = resourceType
            .Extensions
            .Select(item => item.Schema)
            .Append(resourceType.BaseSchema)
            .Concat(
                ScimDeviceSchemas.BlePairingMethods.Where(method
                    => resourceType.Extensions.Any(item
                        => ScimDeviceSchemas.TryGetBlePairingMethod(item.Schema, method.Id, out _))))
            .DistinctBy(schema => schema.Id)
            .OrderBy(schema => schema.Id, StringComparer.Ordinal);

        foreach (var schema in schemas)
        {
            if (!canReadSchema(schema.Id))
            {
                continue;
            }

            _allowedSchemas.Add(schema.Id);
            rules.Add([schema.Id]);
            var fields = SchemaFields(schema, resourceType);
            var descriptors = Describe(schema, fields, canReadField, requestedParents);
            AddFieldRules(schema, descriptors, rules);
        }

        Shape = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rules)));
    }

    /// <summary>
    ///     Stable fingerprint of the effective schema, field and returned-attribute rules frozen for this projection.
    /// </summary>
    public string Shape { get; }

    internal ScimResourceProjection RestrictTo(
        ScimProvisioningScope scope
    ) => new(
        _resourceType,
        schema => AllowsSchema(schema) && scope.CanReadSchema(schema),
        (schema, field) => AllowsField(schema, field) && scope.CanReadField(schema, field),
        _include,
        _exclude,
        _supplied,
        _allGranted);

    internal bool HasValidExtensionContainers(
        JsonElement resource,
        Dictionary<string, ScimSchemaDefinition> remaining
    )
    {
        foreach (var property in resource.EnumerateObject())
        {
            var extension = _resourceType.FindExtension(property.Name);
            if (extension is not null
                && AllowsSchema(extension.Id)
                && (property.Name != extension.Id
                    || !remaining.Remove(extension.Id)
                    || property.Value.ValueKind != JsonValueKind.Object))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Checks the authorized schema captured for this operation, independently of the client's field selection.
    /// </summary>
    public bool AllowsSchema(
        string schema
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        return _allowedSchemas.Contains(schema);
    }

    /// <summary>
    ///     Checks a canonical schema and attribute path captured for this operation, including its parent
    ///     authorization.
    /// </summary>
    public bool AllowsField(
        string schema,
        string path
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(path);

        return _allowedFields.Contains((schema, path));
    }

    /// <summary>
    ///     Checks whether this response selects the canonical field, including all parent grants and selection rules.
    /// </summary>
    public bool IncludesField(
        string schema,
        string path
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(path);

        return _selectedFields.Contains((schema, path));
    }

    private static ScimProtocolException InvalidStoredValue() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The stored attribute does not match its declared type.");
}
