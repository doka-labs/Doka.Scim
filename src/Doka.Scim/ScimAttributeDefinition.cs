namespace Doka.Scim;

/// <summary>Describes a SCIM attribute within its declaring schema or complex attribute.</summary>
[PublicAPI]
public sealed class ScimAttributeDefinition
{
    private readonly ScimAttributeScope _children;
    private readonly bool _declaresMutability;

    /// <summary>Builds an immutable descriptor with RFC 7643 defaults and registered children.</summary>
    /// <param name="name">Local name of the attribute.</param>
    /// <param name="type">SCIM data type.</param>
    /// <param name="multiValued">Whether the attribute holds a list.</param>
    /// <param name="required">Whether a value is required.</param>
    /// <param name="caseExact">Case semantics; null takes the default of the type.</param>
    /// <param name="mutability">
    ///     Write policy. Null takes the default of RFC 7643: <see cref="ScimMutability.Immutable" /> for a "display"
    ///     sub-attribute of a list, <see cref="ScimMutability.ReadWrite" /> for every other attribute.
    /// </param>
    /// <param name="returned">Return characteristic.</param>
    /// <param name="uniqueness">Uniqueness characteristic.</param>
    /// <param name="description">Human-readable description, or null to publish none.</param>
    /// <param name="canonicalValues">Suggested canonical values.</param>
    /// <param name="referenceTypes">Targets of a reference attribute.</param>
    /// <param name="subAttributes">Sub-attributes of a complex attribute.</param>
    /// <param name="requiresProtectedStorage">Whether values stay out of the ordinary attribute tables.</param>
    public ScimAttributeDefinition(
        string name,
        ScimAttributeType type,
        bool multiValued = false,
        bool required = false,
        bool? caseExact = null,
        ScimMutability? mutability = null,
        ScimReturned returned = ScimReturned.Default,
        ScimUniqueness uniqueness = ScimUniqueness.None,
        string? description = null,
        IEnumerable<string>? canonicalValues = null,
        IEnumerable<string>? referenceTypes = null,
        IEnumerable<ScimAttributeDefinition>? subAttributes = null,
        bool requiresProtectedStorage = false
    )
    {
        ArgumentNullException.ThrowIfNull(name);
        var resolvedMutability = mutability ?? ScimMutability.ReadWrite;
        ValidateCharacteristics(type, resolvedMutability, returned, uniqueness);
        Name = ResolveName(name, type);
        Type = type;
        MultiValued = multiValued;
        Required = required;
        CaseExact = ResolveCaseExact(type, caseExact);
        ValidateUniqueness(type, uniqueness);
        Mutability = resolvedMutability;
        _declaresMutability = mutability is not null;
        Returned = returned;
        Uniqueness = uniqueness;
        Description = description;
        RequiresProtectedStorage = requiresProtectedStorage
            || resolvedMutability == ScimMutability.WriteOnly
            || returned == ScimReturned.Never;

        CanonicalValues = ReadCanonicalValues(canonicalValues);
        ReferenceTypes = ReadReferenceTypes(referenceTypes, type);
        _children = subAttributes is null
            ? ScimAttributeScope.Empty
            : new ScimAttributeScope(
                multiValued
                    ? subAttributes.Select(WithListDefaults)
                    : subAttributes,
                true);

        if ((_children.Values.Length > 0) != (Type == ScimAttributeType.Complex))
        {
            throw new ArgumentException(
                "Complex attributes require children and primitive attributes cannot declare them.",
                nameof(subAttributes));
        }

        if (multiValued && _children.Values.Any(static child => !KeepsItsPredefinedMeaning(child)))
        {
            throw new ArgumentException(
                "The sub-attributes primary, type, display and $ref of a list keep their single-valued meaning.",
                nameof(subAttributes));
        }
    }

    /// <summary>Copies a primitive descriptor with another write policy.</summary>
    private ScimAttributeDefinition(
        ScimAttributeDefinition source,
        ScimMutability mutability
    )
    {
        Name = source.Name;
        Type = source.Type;
        MultiValued = source.MultiValued;
        Required = source.Required;
        CaseExact = source.CaseExact;
        Mutability = mutability;
        _declaresMutability = true;
        Returned = source.Returned;
        Uniqueness = source.Uniqueness;
        Description = source.Description;
        RequiresProtectedStorage = source.RequiresProtectedStorage;
        CanonicalValues = source.CanonicalValues;
        ReferenceTypes = source.ReferenceTypes;
        _children = source._children;
    }

    /// <summary>Gets the canonical local name.</summary>
    public string Name { get; }

    /// <summary>Gets the RFC 4648 alphabet used by this binary attribute. The default is standard Base64.</summary>
    public ScimBinaryEncoding BinaryEncoding
    {
        get;
        init => field = Type == ScimAttributeType.Binary && Enum.IsDefined(value)
            ? value
            : throw new ArgumentException("Only a binary attribute can declare a binary encoding.", nameof(value));
    }

    /// <summary>Gets whether trailing padding is required when the last encoding quantum is incomplete.</summary>
    public bool RequiresBinaryPadding
    {
        get;
        init => field = Type == ScimAttributeType.Binary
            ? value
            : throw new ArgumentException("Only a binary attribute can declare its padding policy.", nameof(value));
    }

    /// <summary>Gets the SCIM data type.</summary>
    public ScimAttributeType Type { get; }

    /// <summary>Gets a value indicating whether the attribute contains a list.</summary>
    public bool MultiValued { get; }

    /// <summary>Gets a value indicating whether a value is required.</summary>
    public bool Required { get; }

    /// <summary>
    ///     Gets the discovery characteristic. Only text, binary and reference values have case semantics.
    /// </summary>
    public bool? CaseExact { get; }

    /// <summary>Gets the write policy.</summary>
    public ScimMutability Mutability { get; }

    /// <summary>Gets the return characteristic.</summary>
    public ScimReturned Returned { get; }

    /// <summary>Gets the uniqueness characteristic.</summary>
    public ScimUniqueness Uniqueness { get; }

    /// <summary>Gets whether values require protected persistence outside ordinary resource attribute tables.</summary>
    public bool RequiresProtectedStorage { get; }

    /// <summary>Identifies client-writable values segregated from ordinary resource representations.</summary>
    public bool IsPrivateInput => Mutability == ScimMutability.WriteOnly
        || (Returned == ScimReturned.Never && Mutability != ScimMutability.ReadOnly);

    /// <summary>Gets the human-readable description.</summary>
    public string? Description { get; }

    /// <summary>Gets the suggested canonical values.</summary>
    public ImmutableArray<string> CanonicalValues { get; }

    /// <summary>
    ///     Gets the resource types or URI categories a reference can designate. Registration requires at least one
    ///     target for a reference.
    /// </summary>
    public ImmutableArray<string> ReferenceTypes { get; }

    /// <summary>Gets the declared sub-attributes in registration order.</summary>
    public ImmutableArray<ScimAttributeDefinition> SubAttributes => _children.Values;

    /// <summary>Resolves a local sub-attribute within this attribute.</summary>
    public bool TryGetSubAttribute(
        string? name,
        [NotNullWhen(true)] out ScimAttributeDefinition? attribute
    ) => _children.TryGet(name, out attribute);

    // WHY: RFC 7643 section 2.4 requires the predefined sub-attributes of a list to keep their meanings: primary is a
    // single boolean, type and display are single labels, and $ref is the URI of one target. A redefined primary would
    // silently lose its preference.
    // https://www.rfc-editor.org/rfc/rfc7643#section-2.4
    private static bool KeepsItsPredefinedMeaning(
        ScimAttributeDefinition child
    ) => child.Name.ToUpperInvariant() switch
    {
        "PRIMARY" => child is { Type: ScimAttributeType.Boolean, MultiValued: false },
        "TYPE" or "DISPLAY" => child is { Type: ScimAttributeType.Text, MultiValued: false },
        "$REF" => child is { Type: ScimAttributeType.Reference, MultiValued: false },
        _ => true,
    };

    // WHY: RFC 7643 section 2.4 gives the predefined display of a list the mutability immutable where the schema does
    // not define another one. Only the list knows that its child is this predefined sub-attribute.
    // https://www.rfc-editor.org/rfc/rfc7643#section-2.4
    private static ScimAttributeDefinition WithListDefaults(
        ScimAttributeDefinition child
    ) => child is { Type: ScimAttributeType.Text, MultiValued: false, _declaresMutability: false }
        && string.Equals(child.Name, ScimAttributeNames.Display, StringComparison.OrdinalIgnoreCase)
            ? new ScimAttributeDefinition(child, ScimMutability.Immutable)
            : child;

    private static void ValidateCharacteristics(
        ScimAttributeType type,
        ScimMutability mutability,
        ScimReturned returned,
        ScimUniqueness uniqueness
    )
    {
        if (!Enum.IsDefined(type)
            || !Enum.IsDefined(mutability)
            || !Enum.IsDefined(returned)
            || !Enum.IsDefined(uniqueness))
        {
            throw new ArgumentException("Unknown SCIM schema characteristic.");
        }
    }

    private static string ResolveName(
        string name,
        ScimAttributeType type
    )
    {
        if (type == ScimAttributeType.Reference
            && string.Equals(name, ScimAttributeNames.Ref, StringComparison.OrdinalIgnoreCase))
        {
            return ScimAttributeNames.Ref;
        }

        return ScimAttributeName.IsValid(name)
            ? name
            : throw new ArgumentException("Invalid local SCIM attribute name.", nameof(name));
    }

    private static bool? ResolveCaseExact(
        ScimAttributeType type,
        bool? caseExact
    ) => type switch
    {
        ScimAttributeType.Text => caseExact ?? false,
        ScimAttributeType.Binary or ScimAttributeType.Reference when caseExact != false => true,
        ScimAttributeType.Binary or ScimAttributeType.Reference => throw new ArgumentException(
            "Binary and reference values are case exact.",
            nameof(caseExact)),
        _ when caseExact == true => throw new ArgumentException(
            "This attribute type has no case sensitivity.",
            nameof(caseExact)),
        _ => caseExact,
    };

    private static void ValidateUniqueness(
        ScimAttributeType type,
        ScimUniqueness uniqueness
    )
    {
        if (uniqueness != ScimUniqueness.None
            && type is ScimAttributeType.Binary
                or ScimAttributeType.Boolean
                or ScimAttributeType.DateTime
                or ScimAttributeType.Complex)
        {
            throw new ArgumentException("This attribute type has no uniqueness.", nameof(uniqueness));
        }
    }

    private static ImmutableArray<string> ReadCanonicalValues(
        IEnumerable<string>? canonicalValues
    )
    {
        ImmutableArray<string> values = canonicalValues is null
            ? []
            : [.. canonicalValues];

        // WHY: Hosts compiled without nullable analysis can pass null entries; the guard rejects them here.
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (values.Any(value => value is null))
        {
            throw new ArgumentException("Canonical values must be strings.", nameof(canonicalValues));
        }

        return values;
    }

    private static ImmutableArray<string> ReadReferenceTypes(
        IEnumerable<string>? referenceTypes,
        ScimAttributeType type
    )
    {
        ImmutableArray<string> values = referenceTypes is null
            ? []
            : [.. referenceTypes];

        if (!values.IsEmpty
            && type != ScimAttributeType.Reference)
        {
            throw new ArgumentException("Only reference attributes declare reference types.", nameof(referenceTypes));
        }

        if (values.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Reference target types must be nonempty names.", nameof(referenceTypes));
        }

        return values;
    }
}
