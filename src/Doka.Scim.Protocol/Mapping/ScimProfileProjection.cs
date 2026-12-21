namespace Doka.Scim.Protocol.Mapping;

/// <summary>Applies changes to host-owned account objects through an already authorized resource link.</summary>
[PublicAPI]
public sealed class ScimProfileProjection<TTarget>
    where TTarget : class
{
    private readonly ImmutableArray<ScimProfileMap<TTarget>.Field> _fields;

    internal ScimProfileProjection(
        ScimResourceTypeDefinition type,
        string mappingId,
        string generation,
        ImmutableArray<ScimProfileMap<TTarget>.Field> fields
    )
    {
        ResourceType = type;
        MappingId = mappingId;
        Generation = generation;
        _fields = fields;
    }

    /// <summary>Gets the registered SCIM resource type.</summary>
    public ScimResourceTypeDefinition ResourceType { get; }

    /// <summary>Gets the stable mapping identity.</summary>
    public string MappingId { get; }

    /// <summary>Gets the effective mapping generation.</summary>
    public string Generation { get; }

    /// <summary>Gets the target property names bound to this generation.</summary>
    public IEnumerable<string> Destinations => _fields.Select(item => item.Destination);

    /// <summary>
    ///     Gets the authorized wire coordinates required to compute a destination, including complex containers.
    /// </summary>
    public IEnumerable<(string SchemaId, string Path)> RequiredAttributes(
        string destination
    )
    {
        ArgumentNullException.ThrowIfNull(destination);
        var source = Find(destination)
            .Source;

        var schema = source.Extension ?? ResourceType.BaseSchema.Id;
        yield return (schema, "");
        yield return (schema, source.Root);
        if (source.Child is not null)
        {
            yield return (schema, source.Root + "." + source.Child);
        }
        else if (source.Leaf.Type == ScimAttributeType.Complex)
        {
            foreach (var child in source.Leaf.SubAttributes)
            {
                yield return (schema, source.Root + "." + child.Name);
            }
        }
    }

    /// <summary>
    ///     Computes a target value from the registered ordinary source field. Undefined preserves the target.
    /// </summary>
    public JsonElement Compute(
        string destination,
        JsonElement authoritative
    )
    {
        ArgumentNullException.ThrowIfNull(destination);
        var field = Find(destination);

        return field.Compute(field.Source.Read(authoritative));
    }

    /// <summary>Checks an application override against this compiled destination's CLR type and nullability.</summary>
    public void ValidateComputed(
        string destination,
        JsonElement value
    )
    {
        ArgumentNullException.ThrowIfNull(destination);

        Find(destination)
            .Validate(value);
    }

    /// <summary>
    ///     Assigns a previously computed target value while respecting the target's current local override callback.
    /// </summary>
    public void ApplyComputed(
        TTarget target,
        string destination,
        JsonElement desired
    )
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(target);
        Find(destination)
            .Set(target, desired);
    }

    /// <summary>
    ///     Applies an authorized assignment to its strongly typed property. A release or preserve keeps the host's
    ///     current value.
    ///     The host restores its independently maintained local baseline for RestoreLocal.
    /// </summary>
    public void ApplyEffect(
        TTarget target,
        ScimProfileFieldEffect effect,
        Action<TTarget, string> restoreLocal
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(restoreLocal);
        switch (effect.Action)
        {
            case ScimProfileFieldAction.Assign:
                ApplyComputed(
                    target,
                    effect.Destination,
                    effect.Effective ?? JsonSerializer.SerializeToElement<object?>(null));

                break;
            case ScimProfileFieldAction.RestoreLocal:
                if (_fields
                        .SingleOrDefault(field => field.Destination == effect.Destination)
                        ?.ApplyOverride(target)
                    != true)
                {
                    restoreLocal(target, effect.Destination);
                }

                break;
            case ScimProfileFieldAction.Release:
            case ScimProfileFieldAction.Preserve:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(effect));
        }
    }

    internal ScimProfileMap<TTarget>.Field Find(
        string destination
    ) => _fields.SingleOrDefault(item => item.Destination == destination)
        ?? throw new ArgumentException("The active mapping does not contain this destination.", nameof(destination));

    /// <summary>
    ///     Re-evaluates one mapped field from the current authoritative source after a local override or mapping
    ///     change.
    /// </summary>
    public void Reconcile(
        TTarget target,
        string destination,
        JsonElement authoritative,
        Func<string, bool> mayChange
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentNullException.ThrowIfNull(mayChange);
        var field = _fields.SingleOrDefault(item => item.Destination == destination)
            ?? throw new ArgumentException("The active mapping does not own this destination.", nameof(destination));

        if (mayChange(destination))
        {
            field.ApplySource(target, field.Source.Read(authoritative));
        }
    }

    /// <summary>Sets changed fields permitted by the effective field ownership and local override policy.</summary>
    public void Apply(
        TTarget target,
        JsonElement before,
        JsonElement after,
        Func<string, bool> mayChange
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mayChange);

        Apply(
            target,
            before,
            after,
            mayChange,
            null,
            default,
            default);
    }

    internal void Apply(
        TTarget target,
        JsonElement before,
        JsonElement after,
        Func<string, bool> mayChange,
        IReadOnlySet<string>? derivedFields,
        JsonElement derivedBefore,
        JsonElement derivedAfter
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mayChange);
        if (after.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var field in _fields)
        {
            if (!mayChange(field.Destination))
            {
                continue;
            }

            var derived = derivedFields?.Contains(field.Destination) == true;
            var previous = field.Source.Read(
                derived
                    ? derivedBefore
                    : before);

            var value = field.Source.Read(
                derived
                    ? derivedAfter
                    : after);

            // WHY: Both snapshots can read the same new name after a separate update to the manager.
            var refresh = derived
                && value.ValueKind != JsonValueKind.Undefined
                && (field.Source.Child is not null
                    || (value.ValueKind == JsonValueKind.Object
                        && value.TryGetProperty(ScimAttributeNames.DisplayName, out _)));

            if (!refresh
                && previous.ValueKind == value.ValueKind
                && (value.ValueKind == JsonValueKind.Undefined || JsonElement.DeepEquals(previous, value)))
            {
                continue;
            }

            field.ApplySource(target, value);
        }
    }
}
