namespace Doka.Scim.Protocol.Mapping;

/// <summary>
///     Compiles type-checked profile field assignments for a particular immutable host mapping generation.
/// </summary>
[PublicAPI]
public sealed partial class ScimProfileMap<TTarget>
    where TTarget : class
{
    private readonly List<Field> _fields = [];
    private readonly ScimResourceTypeDefinition _type;

    /// <summary>Starts a named mapping against one registered resource type.</summary>
    public ScimProfileMap(
        ScimResourceTypeDefinition type,
        string mappingId,
        string generation
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(mappingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(generation);
        _type = type;
        MappingId = mappingId;
        Generation = generation;
    }

    /// <summary>Gets the stable host mapping identity.</summary>
    public string MappingId { get; }

    /// <summary>Gets the host generation covering configuration and converter behavior.</summary>
    public string Generation { get; }

    /// <summary>Maps a typed source field to its writable destination with default removal behavior.</summary>
    public ScimProfileMap<TTarget> Text<TSource>(
        Expression<Func<TSource, string?>> source,
        Expression<Func<TTarget, string?>> destination
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        return Text(source, destination, false, null);
    }

    /// <summary>Maps a typed source field with the selected removal behavior.</summary>
    public ScimProfileMap<TTarget> Text<TSource>(
        Expression<Func<TSource, string?>> source,
        Expression<Func<TTarget, string?>> destination,
        bool keepOnRemoval
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        return Text(source, destination, keepOnRemoval, null);
    }

    /// <summary>Maps a typed source field with a local override and default removal behavior.</summary>
    public ScimProfileMap<TTarget> Text<TSource>(
        Expression<Func<TSource, string?>> source,
        Expression<Func<TTarget, string?>> destination,
        Func<TTarget, ScimLocalOverride<string?>>? localOverride
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        return Text(source, destination, false, localOverride);
    }

    /// <summary>
    ///     Maps a text property of a host SCIM contract using its JSON member names and the registered schema.
    /// </summary>
    public ScimProfileMap<TTarget> Text<TSource>(
        Expression<Func<TSource, string?>> source,
        Expression<Func<TTarget, string?>> destination,
        bool keepOnRemoval,
        Func<TTarget, ScimLocalOverride<string?>>? localOverride
    )
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(source);
        var names = new Stack<string>();
        var current = source.Body;
        while (current is MemberExpression
            {
                Member: PropertyInfo { GetMethod: { IsPublic: true, IsStatic: false } } property,
            } member)
        {
            names.Push(
                property.GetCustomAttribute<JsonPropertyNameAttribute>()
                    ?.Name
                ?? property.Name);

            current = member.Expression;
        }

        if (current != source.Parameters[0]
            || names.Count is < 1 or > 2
            || names.Any(name => !ScimAttributeName.IsValid(name)))
        {
            throw ConfigurationError(
                "Expected a SCIM property or subattribute rooted in the source parameter.",
                nameof(source));
        }

        return Text(string.Join(".", names), destination, keepOnRemoval, localOverride);
    }

    /// <summary>Maps a text attribute path with default removal behavior.</summary>
    public ScimProfileMap<TTarget> Text(
        string source,
        Expression<Func<TTarget, string?>> destination
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        return Text(source, destination, false, null);
    }

    /// <summary>Maps a text attribute path with the selected removal behavior.</summary>
    public ScimProfileMap<TTarget> Text(
        string source,
        Expression<Func<TTarget, string?>> destination,
        bool keepOnRemoval
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        return Text(source, destination, keepOnRemoval, null);
    }

    /// <summary>Maps a text attribute path with a local override and default removal behavior.</summary>
    public ScimProfileMap<TTarget> Text(
        string source,
        Expression<Func<TTarget, string?>> destination,
        Func<TTarget, ScimLocalOverride<string?>>? localOverride
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        return Text(source, destination, false, localOverride);
    }

    /// <summary>Maps a single text attribute to a writable profile property.</summary>
    public ScimProfileMap<TTarget> Text(
        string source,
        Expression<Func<TTarget, string?>> destination,
        bool keepOnRemoval,
        Func<TTarget, ScimLocalOverride<string?>>? localOverride
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        var field = Resolve(source);
        if (field.Leaf.Type != ScimAttributeType.Text
            || field.IsList)
        {
            throw ConfigurationError(
                "Expected a single text attribute. Provide a converter for other shapes.",
                nameof(source));
        }

        return Add(field, destination, input => input.GetString(), keepOnRemoval, localOverride);
    }

    /// <summary>
    ///     Uses the supplied converter to compute a value from the selected attribute or multi-value list.
    /// </summary>
    public ScimProfileMap<TTarget> Convert<TValue>(
        string source,
        Expression<Func<TTarget, TValue>> destination,
        Func<JsonElement, TValue> converter,
        bool keepOnRemoval = false,
        Func<TTarget, ScimLocalOverride<TValue>>? localOverride = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(converter);

        return Add(Resolve(source), destination, converter, keepOnRemoval, localOverride);
    }

    /// <summary>Maps the assigned values of one named child of a multi-valued complex attribute.</summary>
    /// <remarks>The converter receives only that child's values, in element order. For a multi-valued child,
    /// each assigned child array is one element. Missing, null and empty child collections do not contribute;
    /// when no values remain, the configured field removal behavior applies.</remarks>
    public ScimProfileMap<TTarget> ConvertValues<TElement, TValue>(
        string source,
        Expression<Func<TTarget, TValue>> destination,
        Func<IReadOnlyList<TElement>, TValue> converter,
        bool keepOnRemoval = false,
        Func<TTarget, ScimLocalOverride<TValue>>? localOverride = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(converter);
        var selected = Resolve(source, collectionChild: true);
        if (!ScimCollectionElementType.Accepts(typeof(TElement), selected.Leaf))
        {
            throw ConfigurationError(
                $"The CLR element type cannot read the registered JSON shape for '{source}'.",
                nameof(source));
        }

        TValue ConvertAssigned(
            JsonElement values
        )
        {
            try
            {
                return converter(
                    values.Deserialize<TElement[]>()
                    ?? throw new InvalidOperationException("Assigned collection values form an array."));
            }
            catch (Exception exception) when (exception is JsonException or FormatException or OverflowException)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The mapped collection contains an incompatible value.");
            }
        }

        return Add(selected, destination, ConvertAssigned, keepOnRemoval, localOverride);
    }

    /// <summary>Freezes the assignments so in-flight work always observes one mapping generation.</summary>
    public ScimProfileProjection<TTarget> Compile() => new(_type, MappingId, Generation, [.. _fields]);

    private ScimProfileMap<TTarget> Add<TValue>(
        Source field,
        Expression<Func<TTarget, TValue>> destination,
        Func<JsonElement, TValue> converter,
        bool keepOnRemoval,
        Func<TTarget, ScimLocalOverride<TValue>>? localOverride
    )
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (destination.Body is not MemberExpression
            {
                Member: PropertyInfo { SetMethod.IsPublic: true } property,
            } member
            || member.Expression != destination.Parameters[0]
            || _fields.Any(existing => existing.Destination == property.Name))
        {
            throw ConfigurationError("Expected a unique direct writable target property.", nameof(destination));
        }

        var nullable = typeof(TValue).IsValueType
            ? Nullable.GetUnderlyingType(typeof(TValue)) is not null
            : new NullabilityInfoContext().Create(property)
                .WriteState
            != NullabilityState.NotNull;

        var clear = Expression
            .Lambda<Action<TTarget>>(
                Expression.Assign(destination.Body, Expression.Default(typeof(TValue))),
                destination.Parameters)
            .Compile();

        var value = Expression.Parameter(typeof(TValue));
        var setter = Expression
            .Lambda<Action<TTarget, TValue?>>(
                Expression.Assign(destination.Body, value),
                destination.Parameters[0],
                value)
            .Compile();

        var binding = new FieldBinding<TValue>(converter, setter, clear, nullable, keepOnRemoval, localOverride);
        _fields.Add(
            new Field(
                field,
                property.Name,
                keepOnRemoval,
                localOverride is not null,
                binding.Compute,
                binding.Set,
                binding.ApplySource,
                binding.ApplyOverride,
                binding.Validate));

        return this;
    }

    private ArgumentException ConfigurationError(
        string message,
        string parameter
    ) => new(
        $"Profile mapping '{MappingId}' (generation '{Generation}', assignment {_fields.Count + 1}): {message}",
        parameter);

    private Source Resolve(
        string input,
        bool collectionChild = false
    )
    {
        if (!ScimFilterParser.TryParsePath(input, out var path)
            || !_type.TryResolveAttribute(path.Schema, path.Attribute, null, out var root)
            || !_type.TryResolveAttribute(path.Schema, path.Attribute, path.SubAttribute, out var field)
            || (path.SubAttribute is not null && root.MultiValued) != collectionChild
            || (collectionChild && (root.Type != ScimAttributeType.Complex || field.Type == ScimAttributeType.Complex))
            || Sensitive(root)
            || Sensitive(field)
            || (field.Type == ScimAttributeType.Complex && field.SubAttributes.Any(Sensitive))
            || (((_type.BaseSchema.Id == ScimIdentitySchemas.User.Id
                        && root.Name is ScimAttributeNames.Active or ScimAttributeNames.Groups)
                    || (_type.BaseSchema.Id == ScimIdentitySchemas.Group.Id && root.Name == ScimAttributeNames.Members))
                && (path.Schema is null
                    || string.Equals(path.Schema, _type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase))))
        {
            throw ConfigurationError("Expected a profile field eligible for projection.", "source");
        }

        var schema = path.Schema is null
            || string.Equals(path.Schema, _type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
                ? null
                : _type.Extensions.Single(extension => string.Equals(
                        extension.Schema.Id,
                        path.Schema,
                        StringComparison.OrdinalIgnoreCase))
                    .Schema.Id;

        return new Source(
            schema,
            root.Name,
            path.SubAttribute is null
                ? null
                : field.Name,
            field,
            field.MultiValued,
            collectionChild);
    }

    private static bool Sensitive(
        ScimAttributeDefinition field
    ) => field.RequiresProtectedStorage
        || field.Mutability == ScimMutability.WriteOnly
        || field.Returned == ScimReturned.Never;
}
