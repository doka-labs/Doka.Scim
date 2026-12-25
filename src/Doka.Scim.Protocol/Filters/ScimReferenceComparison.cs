namespace Doka.Scim.Protocol.Filters;

/// <summary>Resolves reference comparison keys under an explicit service address and resource schema.</summary>
[PublicAPI]
public sealed class ScimReferenceComparison
{
    private readonly string? _comparisonRoot;
    private readonly Uri? _serviceBase;
    private readonly string? _serviceRoot;
    private readonly ImmutableArray<ScimResourceTypeDefinition> _types;
    private readonly HashSet<ScimAttributeDefinition> _versionedReferences = [];

    /// <summary>Binds resource reference declarations and a trusted service address ending in a slash.</summary>
    public ScimReferenceComparison(
        Uri? serviceBase,
        IEnumerable<ScimResourceTypeDefinition>? resourceTypes
    )
    {
        resourceTypes ??=
        [
            ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, ScimDeviceResourceTypes.Device,
            ScimDeviceResourceTypes.EndpointApp,
        ];

        var routes = new HashSet<string>(StringComparer.Ordinal);
        _types = [.. resourceTypes];
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in _types)
        {
            var prefix = CollectionPrefix(type);
            if (!routes.Add(prefix))
            {
                throw new ArgumentException("Reference collection routes must be unique.", nameof(resourceTypes));
            }

            if (!names.Add(type.Name))
            {
                throw new ArgumentException("Reference collection names must be unique.", nameof(resourceTypes));
            }

            foreach (var schema in type
                .Extensions
                .Select(entry => entry.Schema)
                .Prepend(type.BaseSchema))
            {
                var fields = new Stack<ScimAttributeDefinition>(schema.Attributes);
                while (fields.TryPop(out var field))
                {
                    if (field.MultiValued
                        && field.TryGetSubAttribute(ScimAttributeNames.Ref, out var reference))
                    {
                        _versionedReferences.Add(reference);
                    }

                    foreach (var child in field.SubAttributes)
                    {
                        fields.Push(child);
                    }
                }
            }
        }

        if (serviceBase is null)
        {
            return;
        }

        ScimServiceBase.Validate(serviceBase);
        if (!serviceBase.AbsolutePath.EndsWith('/'))
        {
            throw new ArgumentException(
                "Expected an absolute SCIM service base URI ending in a slash.",
                nameof(serviceBase));
        }

        _serviceBase = serviceBase;
        _serviceRoot = ScimServiceBase.ReferenceRoot(serviceBase);
        _comparisonRoot = ScimServiceBase.ComparisonRoot(serviceBase, _types);
    }

    internal static string CollectionPrefix(
        ScimResourceTypeDefinition type
    ) => type.EndpointComparisonPath.Trim('/') + "/";

    internal bool IsVersionComparable(
        ScimAttributeDefinition field
    ) => _versionedReferences.Contains(field);

    internal string InputKey(
        string text,
        ScimAttributeDefinition field
    )
    {
        if (_serviceBase is null
            && (IsVersionComparable(field) || !ScimReferenceUri.TryParse(text, out var uri) || !uri.IsAbsoluteUri))
        {
            return text;
        }

        return GetKey(text, field);
    }

    /// <summary>Computes a comparison key with the version handling declared for this reference field.</summary>
    public string GetKey(
        string value,
        ScimAttributeDefinition attribute
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(attribute);

        return GetKey(value, attribute, IsVersionComparable(attribute));
    }

    internal string GetKey(
        string value,
        ScimAttributeDefinition attribute,
        bool versionComparable
    )
    {
        if (versionComparable && _serviceBase is null)
        {
            throw new InvalidOperationException(
                "SCIM resource reference comparisons require the trusted service base URI.");
        }

        var absolute = Resolve(value);

        // WHY: System.Uri decodes escapes of a URN, which RFC 8141 section 3.1 forbids for a comparison.
        // https://www.rfc-editor.org/rfc/rfc8141#section-3.1
        var normalized = ScimReferenceNormalForm.Normalize(
            absolute.Scheme == "urn"
                ? absolute.OriginalString
                : absolute.AbsoluteUri);

        if (!versionComparable
            || _serviceBase is null
            || !SameAuthority(absolute, _serviceBase))
        {
            return normalized;
        }

        var path = ScimReferenceUri.NormalizePathEscapes(absolute.AbsolutePath);
        if (_serviceRoot is not { } serviceRoot
            || !path.StartsWith(serviceRoot, StringComparison.Ordinal))
        {
            return normalized;
        }

        var suffix = path.AsSpan(serviceRoot.Length);
        var target = ScimServiceBase.InstanceCollection(suffix, _types, _serviceBase);
        if (target is not null
            && attribute.ReferenceTypes.Contains(target.Name))
        {
            var id = suffix[(suffix.LastIndexOf('/') + 1)..];

            return $"{absolute.GetLeftPart(UriPartial.Authority)}{_comparisonRoot}"
                + $"{target.EndpointComparisonPath.AsSpan().Trim('/')}/{id}{normalized.AsSpan(QueryStart(normalized))}";
        }

        return normalized;
    }

    private static int QueryStart(
        string reference
    )
    {
        var start = reference
            .AsSpan()
            .IndexOfAny('?', '#');

        return start < 0
            ? reference.Length
            : start;
    }

    /// <summary>
    ///     Validates an assigned resource reference against its declared target types and returns the comparison key.
    /// </summary>
    public string GetAssignedKey(
        string value,
        ScimAttributeDefinition attribute
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(attribute);
        if (!ScimReferenceUri.Accepts(attribute, value))
        {
            throw InvalidAssignment();
        }

        var declared = attribute.ReferenceTypes;
        if (!declared.Contains(ScimReferenceTypes.Uri))
        {
            var target = Resolve(value);
            var targetType = InstanceType(target);
            if (targetType is null
                ? !declared.Contains(ScimReferenceTypes.External)
                : !declared.Contains(targetType))
            {
                throw InvalidAssignment();
            }
        }

        return GetKey(value, attribute);
    }

    internal void ValidateManagerIdentity(
        JsonElement manager
    )
    {
        if (manager.ValueKind == JsonValueKind.Object
            && manager.TryGetProperty(ScimAttributeNames.Value, out var id)
            && manager.TryGetProperty(ScimAttributeNames.Ref, out var reference))
        {
            ValidateManagerIdentity(id, reference);
        }
    }

    internal void ValidateManagerIdentity(
        JsonElement id,
        JsonElement reference
    )
    {
        if (id.ValueKind == JsonValueKind.String
            && reference.ValueKind == JsonValueKind.String
            && GetLocalResourceId(reference.GetRequiredString(), ScimResourceTypeNames.User) is { } targetId
            && !id.ValueEquals(targetId))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "The manager identifier and reference must identify the same User.");
        }
    }

    internal string? GetLocalResourceId(
        string value,
        string resourceType
    )
    {
        if (_serviceBase is null)
        {
            return null;
        }

        var target = Resolve(value);
        if (InstanceType(target) != resourceType)
        {
            return null;
        }

        var path = target.AbsolutePath;

        return Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
    }

    private string? InstanceType(
        Uri target
    )
    {
        if (_serviceBase is null
            || !SameAuthority(target, _serviceBase)
            || target.Query.Length != 0
            || target.Fragment.Length != 0)
        {
            return null;
        }

        var normalized = ScimReferenceUri.NormalizePathEscapes(target.AbsolutePath);
        if (_serviceRoot is not { } serviceRoot
            || !normalized.StartsWith(serviceRoot, StringComparison.Ordinal))
        {
            return null;
        }

        var path = normalized.AsSpan(serviceRoot.Length);

        return ScimServiceBase.InstanceCollection(path, _types, _serviceBase)
            ?.Name;
    }

    private Uri Resolve(
        string text
    )
    {
        if (!ScimReferenceUri.TryParse(text, out var reference))
        {
            throw InvalidAssignment();
        }

        if (reference.IsAbsoluteUri)
        {
            return reference;
        }

        if (_serviceBase is null)
        {
            throw new InvalidOperationException("Relative SCIM references require the trusted service base URI.");
        }

        return new Uri(_serviceBase, reference);
    }

    private static ScimProtocolException InvalidAssignment() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The reference is invalid for its declared target.");

    private static bool SameAuthority(
        Uri left,
        Uri right
    ) => left.Scheme == right.Scheme
        && left.IdnHost == right.IdnHost
        && left.Port == right.Port
        && !ScimServiceBase.HasUserInfo(left);
}
