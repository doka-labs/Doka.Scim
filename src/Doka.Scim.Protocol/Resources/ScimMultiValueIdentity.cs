namespace Doka.Scim.Protocol.Resources;

/// <summary>Checks list identities against assigned component values in their declared types.</summary>
internal static class ScimMultiValueIdentity
{
    internal static bool HasServerAssignedKey(
        string schemaId,
        ScimAttributeDefinition list
    ) => list is { Type: ScimAttributeType.Complex, MultiValued: true }
        && list.TryGetSubAttribute(ScimAttributeNames.Type, out var type)
        && list.TryGetSubAttribute(ScimAttributeNames.Value, out var value)
        && (type.Mutability == ScimMutability.ReadOnly || value.Mutability == ScimMutability.ReadOnly)
        && !ScimStandardSchemas.Registry.TryResolveSchemaPrefix(schemaId, out _);

    internal static void Validate(
        string schemaId,
        ScimAttributeDefinition list,
        JsonElement values,
        ScimFilterEvaluator evaluator
    )
    {
        if (list.Type != ScimAttributeType.Complex
            || values.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        if (schemaId == ScimIdentitySchemas.Group.Id
            && list.Name == ScimAttributeNames.Members)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in values.EnumerateArray())
            {
                var value = Read(member, ScimAttributeNames.Value);
                if (value.ValueKind == JsonValueKind.String
                    && !ids.Add(value.GetRequiredString()))
                {
                    throw ScimJsonInput.Invalid();
                }
            }

            return;
        }

        if (!list.TryGetSubAttribute(ScimAttributeNames.Type, out var type)
            || !list.TryGetSubAttribute(ScimAttributeNames.Value, out var attribute))
        {
            return;
        }

        HashSet<(object?, object?)> pairs = [];
        foreach (var entry in values.EnumerateArray())
        {
            if (!pairs.Add(
                (ComponentKey(type, Read(entry, type.Name), evaluator),
                    ComponentKey(attribute, Read(entry, attribute.Name), evaluator))))
            {
                throw ScimJsonInput.Invalid();
            }
        }
    }

    internal static object? ComponentKey(
        ScimAttributeDefinition field,
        JsonElement value,
        ScimFilterEvaluator evaluator
    )
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (!field.MultiValued)
        {
            return Scalar(value);
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw ScimJsonInput.Invalid();
        }

        if (value.GetArrayLength() == 0)
        {
            return null;
        }

        var keys = new object?[value.GetArrayLength()];
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            keys[index++] = Scalar(item);
        }

        return new ComponentSequence(keys);

        object? Scalar(
            JsonElement item
        ) => ScimPrimitiveValue.IsValid(field, item)
            ? evaluator.ListComponentKey(field, item)
            : throw ScimJsonInput.Invalid();
    }

    private static JsonElement Read(
        JsonElement element,
        string name
    )
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw ScimJsonInput.Invalid();
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.Null
                    ? default
                    : property.Value;
            }
        }

        return default;
    }

    private sealed class ComponentSequence : IEquatable<ComponentSequence>
    {
        private readonly object?[] _keys;

        public ComponentSequence(
            object?[] keys
        )
        {
            _keys = keys;
        }

        public bool Equals(
            ComponentSequence? other
        ) => other is not null
            && _keys
                .AsSpan()
                .SequenceEqual(other._keys);

        public override bool Equals(
            object? obj
        ) => obj is ComponentSequence other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var key in _keys)
            {
                hash.Add(key);
            }

            return hash.ToHashCode();
        }
    }
}
